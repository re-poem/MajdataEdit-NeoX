using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using NLua;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataEdit_NeoX.Models.Plugin;

/// <summary>从一个 Lua 文件加载的有序动作表；Process 都在后台线程跑。</summary>
public sealed class LuaPlugin : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<PluginAction> _actions = [];
    private readonly LuaFunction[] _processes;
    private readonly LuaSandbox _sandbox;
    private bool _disposed;

    public string Name { get; }
    public IReadOnlyList<PluginAction> Actions => _actions;

    public LuaPlugin(string file)
    {
        Name = Path.GetFileNameWithoutExtension(file);
        if (new FileInfo(file).Length > LuaSandbox.MaxSourceBytes)
            throw new InvalidDataException($"插件源码超过 {LuaSandbox.MaxSourceBytes} 字节：{Name}");

        _sandbox = new LuaSandbox();
        try
        {
            var result = _sandbox.ExecutePluginSource(File.ReadAllText(file), "@" + file);
            var length = _sandbox.Length(result);
            if (length < 1)
                throw new InvalidDataException($"插件 {Name} 的动作数组是空的");
            if (length > LuaSandbox.MaxActions)
                throw new InvalidDataException($"插件 {Name} 的动作数超过 {LuaSandbox.MaxActions}");

            var processes = new List<LuaFunction>();
            for (var i = 1; i <= length; i++)
            {
                if (result[i] is not LuaTable entry || entry["Process"] is not LuaFunction process)
                    continue;

                var name = entry["Name"] is string customName && customName.Length > 0
                    ? customName
                    : $"action_{i}";
                var nameKey = entry["NameKey"] is string key && key.Length > 0 ? key : null;
                var icon = ParseIcon(entry["Icon"] as string);
                var gesture = ParseGesture(entry["Gesture"] as string, Name, name);

                var index = processes.Count;
                processes.Add(process);
                _actions.Add(new PluginAction(Name, name, input => RunAsync(index, input), nameKey, icon, gesture));
            }

            _processes = processes.ToArray();
        }
        catch
        {
            _sandbox.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Icon 是路径表达式（同 StreamGeometry 内容）；空或写错都当作没图标，别让一个图标毁掉整个插件。
    /// Geometry 认创建它的线程，而插件在后台线程加载，所以得回 UI 线程建，否则菜单一用就抛跨线程异常。
    /// </summary>
    private static Geometry? ParseIcon(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return null;
        try
        {
            return Dispatcher.UIThread.CheckAccess()
                ? Geometry.Parse(expression)
                : Dispatcher.UIThread.Invoke(() => Geometry.Parse(expression));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Invalid plugin icon expression: {ex.Message}");
            return null;
        }
    }

    private static KeyGesture? ParseGesture(string? text, string pluginName, string actionName)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return KeyGesture.Parse(text);
        }
        catch
        {
            return null;
        }
    }

    private async Task<string> RunAsync(int index, string input)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ObjectDisposedException.ThrowIf(_disposed, Name);
                return _sandbox.RunAction(_processes[index], input);
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // 正在跑的动作最多被时间预算打断（2 秒），等它收尾再拆 Lua 状态
        _gate.Wait();
        _sandbox.Dispose();
        _gate.Release();
    }
}
