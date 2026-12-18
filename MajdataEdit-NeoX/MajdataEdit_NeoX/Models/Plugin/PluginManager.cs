using MajdataEdit_NeoX.Base;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataEdit_NeoX.Models.Plugin;

/// <summary>Process-wide registry of user Lua plugins.</summary>
public sealed class PluginManager : IDisposable
{
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    // 列表整体换引用：UI 线程枚举到的一定是某一版完整快照
    private volatile IReadOnlyList<LuaPlugin> _plugins = [];

    public IReadOnlyList<LuaPlugin> Plugins => _plugins;

    /// <summary>列表换完之后触发；不在 UI 线程上，订阅方自己派发。</summary>
    public Action? OnPluginsChanged;

    /// <summary>
    /// 重新扫目录加载全部插件。编译与顶层 chunk 都在后台线程跑，别卡启动——
    /// 调用方 await 完再去看 <see cref="Plugins"/>。加载失败只写调试输出，不打扰用户。
    /// </summary>
    public async Task ReregisterAsync()
    {
        await _reloadGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var loaded = await Task.Run(Scan).ConfigureAwait(false);

            var old = _plugins;
            _plugins = loaded;

            // 旧插件可能还有动作在跑，丢弃也放后台，别卡调用方
            await Task.Run(() => { foreach (var plugin in old) plugin.Dispose(); }).ConfigureAwait(false);
        }
        finally
        {
            _reloadGate.Release();
        }

        OnPluginsChanged?.Invoke();
    }

    private static List<LuaPlugin> Scan()
    {
        var loaded = new List<LuaPlugin>();
        try
        {
            Directory.CreateDirectory(MajEnv.LuaPluginsPath);
            foreach (var file in Directory.EnumerateFiles(MajEnv.LuaPluginsPath, "*.lua")
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                // 以 '-' 开头的不加载
                if (Path.GetFileName(file).StartsWith('-')) continue;

                try { loaded.Add(new LuaPlugin(file)); }
                catch (Exception ex) { Debug.WriteLine($"Loading Lua plugin {file} failed: {ex}"); }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Scanning Lua plugins failed: {ex}");
        }

        return loaded;
    }

    public void Dispose()
    {
        var plugins = _plugins;
        _plugins = [];
        foreach (var plugin in plugins) plugin.Dispose();
    }
}
