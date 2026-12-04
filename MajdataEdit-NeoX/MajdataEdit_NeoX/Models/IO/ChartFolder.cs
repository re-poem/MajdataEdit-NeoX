using Avalonia.Platform.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MajdataEdit_NeoX.Models.IO;

/// <summary>谱面目录里的媒体文件种类，决定认哪些前缀、归档成什么名字。</summary>
public enum ChartMediaKind
{
    /// <summary>背景图：<c>bg.&lt;图片后缀&gt;</c>，归档为 <c>bg-old.&lt;后缀&gt;</c>。</summary>
    Cover,
    /// <summary>背景视频：<c>bg.</c> / <c>pv.</c> / <c>mv.&lt;视频后缀&gt;</c>，归档为 <c>&lt;前缀&gt;-old.&lt;后缀&gt;</c>。</summary>
    Video,
}

/// <summary>
/// 一个谱面目录（<c>maidata.txt</c> + <c>track</c> + <c>bg</c>/<c>pv</c>/<c>mv</c>）的 Storage 句柄视图。
///
/// 谱面的读写全程只经过 <see cref="IStorageFolder"/> / <see cref="IStorageFile"/>，不依赖本地路径：
/// Android 的 <c>content://</c> 与 Browser 的沙箱目录都拿不到本地路径，按路径拼 System.IO 会直接失败。
/// 只有必须把路径交给外部消费者（播放器进程）时才用 <see cref="FolderLocalPath"/> 之类的属性，
/// 取不到就由调用方降级。
/// </summary>
public sealed class ChartFolder
{
    public const string MaidataName = "maidata.txt";
    private static readonly string[] TrackNames = ["track.mp3", "track.ogg"];

    // 前缀按整个文件名主干比较（不含扩展名），所以 bg-old.png、bg2.png 都不会命中。
    // bg 两边都占，靠扩展名决定归封面还是视频：bg.png 是封面，bg.mp4 是视频。
    private static readonly string[] CoverPrefixes = ["bg"];
    private static readonly string[] VideoPrefixes = ["bg", "pv", "mv"];
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"];
    private static readonly string[] VideoExtensions = [".mp4", ".avi", ".mkv", ".mov", ".webm"];

    private ChartFolder(IStorageFolder folder, string sessionKey)
    {
        Folder = folder;
        SessionKey = sessionKey;
    }

    public IStorageFolder Folder { get; }

    /// <summary>
    /// 谱面会话的持久标识，用于编辑记录的存取。优先用目录的 bookmark（跨重启稳定），
    /// 平台不支持 bookmark 时退回 <see cref="IStorageItem.Path"/>（Android 上是稳定的 content:// URI）。
    /// </summary>
    public string SessionKey { get; }

    public IStorageFile? Maidata { get; private set; }
    public IStorageFile? Track { get; private set; }
    public IStorageFile? Cover { get; private set; }
    public IStorageFile? Video { get; private set; }

    /// <summary>谱面目录的本地路径；平台上是非文件 URI（Android 的 <c>content://</c>、Browser 沙箱）时为 <c>null</c>。</summary>
    public string? FolderLocalPath => LocalPathOf(Folder);
    public string? MaidataLocalPath => LocalPathOf(Maidata);
    public string? TrackLocalPath => LocalPathOf(Track);
    public string? CoverLocalPath => LocalPathOf(Cover);
    public string? VideoLocalPath => LocalPathOf(Video);

    /// <summary>
    /// 取存储项在本地文件系统上的路径，供确实需要路径的消费者（外部播放器进程等）使用。
    /// 只认 <c>file:</c> URI；其余 scheme 没有本地路径，返回 <c>null</c> 由调用方降级。
    /// </summary>
    private static string? LocalPathOf(IStorageItem? item)
        => item?.Path is { IsFile: true } uri ? uri.LocalPath : null;

    /// <summary>
    /// 打开一个谱面目录。<paramref name="createMaidata"/> 为 true 时（新建谱面）
    /// 会在缺失时创建一个空的 <c>maidata.txt</c>。
    /// </summary>
    /// <returns>目录里缺少 maidata.txt 或 track 时返回 <c>null</c>。</returns>
    public static async Task<ChartFolder?> OpenAsync(IStorageFolder folder, bool createMaidata = false)
    {
        var sessionKey = await GetSessionKeyAsync(folder);
        var chart = new ChartFolder(folder, sessionKey);

        chart.Maidata = await GetFileAsync(folder, MaidataName);
        if (chart.Maidata is null)
        {
            if (!createMaidata) return null;
            chart.Maidata = await folder.CreateFileAsync(MaidataName);
        }

        await chart.ScanAsync();
        return chart.Track is null ? null : chart;
    }

    /// <summary>重新扫描目录内容（重载谱面时用）。</summary>
    public async Task RefreshAsync()
    {
        Maidata = await GetFileAsync(Folder, MaidataName);
        await ScanAsync();
    }

    public async Task<string> ReadMaidataAsync()
    {
        var file = Maidata ?? throw new InvalidOperationException("maidata.txt is not available.");
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync();
    }

    public async Task WriteMaidataAsync(string text)
    {
        // 用 CreateFileAsync 而不是直接 OpenWriteAsync：前者会把已存在的文件截断，
        // 否则写短内容时旧内容的尾巴会留在文件里。
        var file = await Folder.CreateFileAsync(MaidataName)
            ?? throw new IOException($"Cannot create {MaidataName}.");
        await using (var stream = await file.OpenWriteAsync())
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
        }
        Maidata = file;
    }

    /// <summary>
    /// 把 <paramref name="source"/> 导入为规范的 <c>bg.&lt;ext&gt;</c> / <c>pv.&lt;ext&gt;</c>，
    /// 目录里同类的旧文件先归档成 <c>&lt;原名主干&gt;-old.&lt;ext&gt;</c>。
    /// </summary>
    public async Task<IStorageFile> ImportAsync(IStorageFile source, ChartMediaKind kind)
    {
        var prefix = PrimaryPrefixOf(kind);
        var extension = Path.GetExtension(source.Name);
        if (string.IsNullOrEmpty(extension))
            throw new ArgumentException("Source file has no extension.", nameof(source));

        // 先落到临时文件再归档：源文件可能就是目录里现有的 bg.*，直接归档会把它删掉。
        var tempName = $".{prefix}-import-{Guid.NewGuid():N}.tmp";
        var temp = await Folder.CreateFileAsync(tempName)
            ?? throw new IOException($"Cannot create {tempName}.");
        try
        {
            await CopyAsync(source, temp);

            // 归档旧文件；-old 不命中 IsMedia，等于存起来。同名归档会被覆盖，与旧行为一致。
            foreach (var existing in await GetFilesAsync(Folder))
            {
                if (!IsMedia(existing.Name, kind)) continue;

                var archiveName = $"{Path.GetFileNameWithoutExtension(existing.Name)}-old{Path.GetExtension(existing.Name)}";
                var archive = await Folder.CreateFileAsync(archiveName)
                    ?? throw new IOException($"Cannot create {archiveName}.");
                await CopyAsync(existing, archive);
                await existing.DeleteAsync();
            }

            var destination = await Folder.CreateFileAsync(prefix + extension)
                ?? throw new IOException($"Cannot create {prefix + extension}.");
            await CopyAsync(temp, destination);

            await RefreshAsync();
            return destination;
        }
        finally
        {
            try { await temp.DeleteAsync(); } catch { /* 清不掉临时文件不影响导入结果 */ }
        }
    }

    private async Task ScanAsync()
    {
        Track = null;
        foreach (var name in TrackNames)
            if ((Track = await GetFileAsync(Folder, name)) is not null) break;

        // 两类共用一次遍历：同名主干靠扩展名分开，所以 bg.png 归封面、bg.mp4 归视频，
        // 同类的多个候选（bg.png + bg.jpg）取枚举到的第一个。
        Cover = null;
        Video = null;
        foreach (var file in await GetFilesAsync(Folder))
        {
            if (Cover is null && IsMedia(file.Name, ChartMediaKind.Cover)) Cover = file;
            else if (Video is null && IsMedia(file.Name, ChartMediaKind.Video)) Video = file;
            if (Cover is not null && Video is not null) break;
        }
    }

    /// <summary>导入时用的规范前缀：封面一律 <c>bg</c>，视频一律 <c>pv</c>（<c>mv</c> 之类不保留）。</summary>
    private static string PrimaryPrefixOf(ChartMediaKind kind) =>
        kind == ChartMediaKind.Cover ? "bg" : "pv";

    /// <summary>文件名主干是该类认的前缀（整段相等）、扩展名也在该类认的集合里才算数。</summary>
    private static bool IsMedia(string name, ChartMediaKind kind)
    {
        var extension = Path.GetExtension(name);
        if (extension.Length == 0) return false;

        var prefixes = kind == ChartMediaKind.Cover ? CoverPrefixes : VideoPrefixes;
        var extensions = kind == ChartMediaKind.Cover ? ImageExtensions : VideoExtensions;

        return prefixes.Contains(Path.GetFileNameWithoutExtension(name), StringComparer.OrdinalIgnoreCase)
               && extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<string> GetSessionKeyAsync(IStorageItem item)
    {
        if (item.CanBookmark)
        {
            try
            {
                if (await item.SaveBookmarkAsync() is { Length: > 0 } bookmark)
                    return "bookmark:" + bookmark;
            }
            catch
            {
                // bookmark 被系统拒绝时退回 Path
            }
        }

        return item.Path?.ToString() ?? item.Name;
    }

    private static async Task<IStorageFile?> GetFileAsync(IStorageFolder folder, string name)
    {
        try
        {
            return await folder.GetFileAsync(name);
        }
        catch
        {
            // 不存在的文件在不同平台上的表现不一致（null / 异常），统一按"没有"处理
            return null;
        }
    }

    /// <summary>列出目录里的文件；目录不可枚举（权限被收回等）时当作空目录。</summary>
    private static async Task<IStorageFile[]> GetFilesAsync(IStorageFolder folder)
    {
        var files = new List<IStorageFile>();
        try
        {
            await foreach (var item in folder.GetItemsAsync())
                if (item is IStorageFile file) files.Add(file);
        }
        catch
        {
            // 降级成空目录，调用方各自当作没有媒体
        }
        return [.. files];
    }

    private static async Task CopyAsync(IStorageFile source, IStorageFile destination)
    {
        await using var input = await source.OpenReadAsync();
        await using var output = await destination.OpenWriteAsync();
        await input.CopyToAsync(output);
    }
}
