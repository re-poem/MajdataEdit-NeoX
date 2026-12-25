using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TextMateSharp.Internal.Themes.Reader;
using TextMateSharp.Themes;

namespace MajdataEdit_NeoX.Types.EmbeddedResource;

/// <summary>
/// VSCode 默认亮/暗主题（Dark Modern / Light Modern）的配色。
/// 两份 json 抄自 VSCode 官方 theme-defaults，include 链已展开成自包含文件，放在 Assets/Themes 下当嵌入资源；
/// TextMate 语法文件不含颜色，simai 的高亮全靠它们。
/// </summary>
public static class Theme
{
    public enum Kind
    {
        Dark,
        Light,
    }

    private const string DarkFile = "vscode_dark_modern.json";
    private const string LightFile = "vscode_light_modern.json";

    private static readonly Dictionary<Kind, IRawTheme> Cache = [];

    public static IRawTheme Get(Kind kind)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(kind, out var cached))
                return cached;

            var theme = Load(kind == Kind.Dark ? DarkFile : LightFile);
            Cache[kind] = theme;
            return theme;
        }
    }

    private static IRawTheme Load(string fileName)
    {
        var assembly = typeof(Theme).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(fileName, StringComparison.Ordinal))
            ?? throw new FileNotFoundException($"缺少主题资源 {fileName}");
        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return ThemeReader.ReadThemeSync(reader);
    }
}
