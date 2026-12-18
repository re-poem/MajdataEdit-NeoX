using KeraLua;
using NLua;
using System;
using System.Diagnostics;
using System.IO;
using Lua = NLua.Lua;
using LuaFunction = NLua.LuaFunction;

namespace MajdataEdit_NeoX.Models.Plugin;

/// <summary>
/// 插件脚本的执行环境：独立的 _ENV 加标准库白名单，脚本看不到 CLR 和会落盘的 io/os 部分。
/// 想加白名单项改 <see cref="EnvironmentScript"/> 即可，别在这里零散补全局。
/// 同一实例一次只允许一个线程进来，调用方负责串行化（见 LuaPlugin）。
/// </summary>
public sealed class LuaSandbox : IDisposable
{
    /// <summary>单文件源码上限，防止有人塞几 MB 的二进制进插件目录。</summary>
    public const int MaxSourceBytes = 256 * 1024;
    /// <summary>单插件动作数上限，菜单项不能无限长。</summary>
    public const int MaxActions = 64;
    /// <summary>Process 返回值上限，避免超大字符串整个塞进编辑器。</summary>
    public const int MaxResultLength = 4 * 1024 * 1024;

    private const int MaxLoadTimeMsMs = 1000;
    private const int MaxExecutionTimeMs = 2000;

    // Count 钩子每多少条指令回调一次：太小拖慢执行，太大打断不及时（10k ≈ 0.3ms）。
    private const int HookInterval = 10_000;

    /// <summary>构建隔离环境的脚本，跑一次，return 出来的表就是插件的全部视野。</summary>
    private const string EnvironmentScript = """
        local function readonly(name, lib)
            return setmetatable({}, {
                __index = lib,
                __newindex = function(_, key)
                    error(name .. ' is read-only, cannot add: ' .. tostring(key), 2)
                end,
                __metatable = false,
            })
        end

        local env = {}
        env._G = env
        env._VERSION = _VERSION

        env.assert = assert
        env.error = error
        env.ipairs = ipairs
        env.pairs = pairs
        env.next = next
        env.select = select
        env.tonumber = tonumber
        env.tostring = tostring
        env.type = type
        env.pcall = pcall
        env.xpcall = xpcall
        env.rawget = rawget
        env.rawset = rawset
        env.rawequal = rawequal
        env.rawlen = rawlen
        env.setmetatable = setmetatable
        env.getmetatable = getmetatable

        -- string.dump 出来的字节码 load 也收不了（只收文本 chunk），留着只会误用
        local string_view = {}
        for key, value in pairs(string) do
            if key ~= 'dump' then string_view[key] = value end
        end
        -- 方法调用走字符串元表的 __index，不换掉的话 ("x").dump 还是摸得到原表
        local string_meta = getmetatable('')
        if string_meta ~= nil then string_meta.__index = string_view end

        -- 库用只读代理包一层，取值照常转发，赋值直接报错
        env.string = readonly('string', string_view)
        env.table = readonly('table', table)
        env.math = readonly('math', math)
        env.utf8 = readonly('utf8', utf8)
        -- 预算钩子是 per-thread 的，协程线程不继承，coroutine 里写死循环拦不住
        env.coroutine = readonly('coroutine', coroutine)

        -- os 只留不影响外界的几个，去掉 getenv/remove/rename/execute/exit
        env.os = readonly('os', {
            date = os.date,
            time = os.time,
            clock = os.clock,
            difftime = os.difftime,
        })

        -- collectgarbage 只放行查询类选项，stop/setpause/generational 这类改 GC 行为的不给
        local rawcollectgarbage = collectgarbage
        env.collectgarbage = function(option, ...)
            if option == nil or option == 'collect' or option == 'count'
                or option == 'isrunning' or option == 'step' then
                return rawcollectgarbage(option, ...)
            end
            error('collectgarbage: only count/isrunning/step are allowed in the sandbox', 2)
        end

        -- 原生 load 默认把 _ENV 设成 _G（能摸到 luanet/io），这里固定成 env 且只收文本 chunk
        local rawload = load
        env.load = function(chunk, name)
            return rawload(chunk, name or '=(load)', 't', env)
        end

        -- print 写不出控制台也看不到，转到 C# 的 Debug.WriteLine
        env.print = function(...)
            local parts = {}
            for index = 1, select('#', ...) do
                parts[index] = tostring((select(index, ...)))
            end
            __print__(table.concat(parts, '\t'))
        end

        return env
        """;

    private readonly Lua _lua;
    private readonly LuaFunction _load;
    private readonly LuaHookFunction _hook;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private int _budgetMs;
    private volatile bool _timedOut;

    public LuaSandbox()
    {
        _hook = OnHook;
        _lua = new Lua();
        _lua["__print__"] = (Action<string>)(line => Debug.WriteLine($"[lua] {line}"));
        try
        {
            var built = _lua.DoString(EnvironmentScript);
            var environment = built.Length > 0 ? built[0] as LuaTable : null;
            _load = environment?["load"] as LuaFunction
                    ?? throw new InvalidOperationException("Lua 沙箱环境构建失败");
        }
        catch
        {
            _lua.Dispose();
            throw;
        }
    }

    /// <summary>编译并在沙箱环境里执行插件源码，返回脚本的返回值。</summary>
    public LuaTable ExecutePluginSource(string source, string chunkName)
    {
        // 只收文本 chunk：预编译字节码跟 Lua 版本绑死，版本一换就炸
        var compiled = TimeLimited(MaxLoadTimeMsMs, () => _load.Call(source, chunkName));
        if (compiled.Length == 0 || compiled[0] is not LuaFunction chunk)
        {
            var message = compiled.Length > 1 ? compiled[1]?.ToString() : "unknown";
            throw new InvalidDataException($"插件编译失败：{message}");
        }

        var values = TimeLimited(MaxLoadTimeMsMs, () => chunk.Call());
        if (values.Length == 0 || values[0] is not LuaTable result)
            throw new InvalidDataException(
                $"插件 {Path.GetFileNameWithoutExtension(chunkName)} 必须返回动作数组");

        return result;
    }

    /// <summary>取数组表的长度（rawlen，不触发 __len 元方法）。</summary>
    public int Length(LuaTable table)
    {
        var state = _lua.State;
        var top = state.GetTop();
        try
        {
            _lua.Push(table);
            return state.RawLen(-1);
        }
        finally
        {
            state.SetTop(top);
        }
    }

    /// <summary>调用一个 Process，返回值必须是字符串。</summary>
    public string RunAction(LuaFunction process, string input)
    {
        var values = TimeLimited(MaxExecutionTimeMs, () => process.Call(input));
        if (values.Length == 0 || values[0] is not string result)
            throw new InvalidDataException("Process 必须返回字符串，实际返回 "
                                           + (values.Length == 0 ? "nil" : values[0]?.GetType().Name ?? "nil"));

        if (result.Length > MaxResultLength)
            throw new InvalidDataException($"Process 返回值超过 {MaxResultLength} 字符");

        return result;
    }

    /// <summary>限时跑一段 Lua；超时由 count 钩子抛 Lua error 打断，这里换成 TimeoutException。</summary>
    private T TimeLimited<T>(int budgetMs, Func<T> body)
    {
        _budgetMs = budgetMs;
        _timedOut = false;
        _clock.Restart();
        _lua.State.SetHook(_hook, LuaHookMask.Count, HookInterval);
        try
        {
            var result = body();
            if (!_timedOut) return result;
        }
        catch (Exception) when (_timedOut)
        {
            // 钩子抛的 lua_error 被 NLua 转成了异常；这里统一换成宿主异常
        }
        finally
        {
            _lua.State.SetHook(null!, LuaHookMask.Disabled, 0);
        }

        throw new TimeoutException("plugin execution timed out");
    }

    /// <summary>Count 钩子：每 <see cref="HookInterval"/> 条指令看一次时钟，超了抛 Lua error 打断。</summary>
    private void OnHook(IntPtr state, IntPtr ar)
    {
        if (!_timedOut && _clock.ElapsedMilliseconds <= _budgetMs) return;

        _timedOut = true;
        // lua_error 会 longjmp 回最近的 pcall，NLua 那边转成 LuaScriptException；
        // 不能在这里抛托管异常，穿过 native 帧会炸。
        KeraLua.Lua.FromIntPtr(state).Error("plugin execution timed out");
    }

    public void Dispose() => _lua.Dispose();
}
