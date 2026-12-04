using Avalonia.Threading;
using System;
using System.Diagnostics;
using System.IO;

namespace MajdataEdit_NeoX.Managers;

/// <summary>
/// 盯着当前 <c>maidata.txt</c>，别的程序（编辑器、同步盘）写它时报一声。
///
/// 只走 <see cref="FileSystemWatcher"/>，所以要有本地路径：Android 的 <c>content://</c>
/// 和 Browser 沙箱拿不到，给 <see cref="Watch"/> 传 <c>null</c> 就等于关掉。
///
/// 一次写盘常常打好几个事件（Create + Change + Rename，原子替换是后两个），
/// 所以合并到静默 <see cref="Debounce"/> 之后只发一次 <see cref="Changed"/>，且在 UI 线程上发。
/// 自己写的盘用 <see cref="Suppress"/> 挡；漏挡不算错——订阅方还会比一次内容。
/// </summary>
public sealed class MaidataWatcher : IDisposable
{
    /// <summary>静默这么久没有新事件才算一次改动。</summary>
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly object _gate = new();
    private readonly DispatcherTimer _debounceTimer;

    private FileSystemWatcher? _watcher;
    private int _suppressed;
    private bool _disposed;

    public MaidataWatcher()
    {
        _debounceTimer = new DispatcherTimer { Interval = Debounce };
        _debounceTimer.Tick += OnDebounceElapsed;
    }

    /// <summary>文件被外部改动（已合并、已在 UI 线程）。</summary>
    public event Action? Changed;

    /// <summary>换监听目标；<paramref name="maidataLocalPath"/> 为空即停止监听。</summary>
    public void Watch(string? maidataLocalPath)
    {
        lock (_gate)
        {
            if (_disposed) return;

            _debounceTimer.Stop();
            StopWatcher();

            if (string.IsNullOrEmpty(maidataLocalPath)) return;
            if (Path.GetDirectoryName(maidataLocalPath) is not { Length: > 0 } directory) return;

            try
            {
                var watcher = new FileSystemWatcher(directory, Path.GetFileName(maidataLocalPath))
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size
                                   | NotifyFilters.FileName | NotifyFilters.CreationTime,
                };
                watcher.Changed += Queue;
                watcher.Created += Queue;
                watcher.Deleted += Queue;
                watcher.Renamed += Queue;
                watcher.EnableRaisingEvents = true;
                _watcher = watcher;
            }
            catch (Exception ex)
            {
                // 目录不可用 / 路径不是本地的：没有监听而已，不该拖垮打开谱面。
                Debug.WriteLine($"[MaidataWatcher] watch: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 压下接下来的改动（自己写盘时用）。用 <c>using</c> 包住<b>整段</b>写操作（包括它的 await），
    /// Dispose 即恢复。事件是内核异步投递的，偶尔会晚到 using 之外——那种漏挡由订阅方比内容兜住。
    /// </summary>
    public IDisposable Suppress()
    {
        lock (_gate) _suppressed++;
        return new Suppression(this);
    }

    /// <summary>
    /// 事件来自后台线程。压制期间到达的整批直接丢，
    /// 判定与起停都挪到 UI 线程（也正是订阅方要的线程）。
    /// </summary>
    private void Queue(object sender, FileSystemEventArgs e)
    {
        if (Muted) return;
        Dispatcher.UIThread.Post(RestartDebounce);
    }

    /// <summary>当前是否该忽略（自己写盘 / 已释放）。</summary>
    private bool Muted
    {
        get
        {
            lock (_gate) return _disposed || _suppressed > 0;
        }
    }

    private void RestartDebounce()
    {
        if (_disposed) return;
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnDebounceElapsed(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();
        if (Muted) return;
        Changed?.Invoke();
    }

    private void StopWatcher()
    {
        if (_watcher is null) return;
        try
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MaidataWatcher] stop: {ex.Message}");
        }
        _watcher = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer.Stop();
            StopWatcher();
        }
    }

    private sealed class Suppression(MaidataWatcher owner) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            lock (owner._gate) owner._suppressed--;
        }
    }
}
