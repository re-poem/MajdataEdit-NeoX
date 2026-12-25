using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using MajSimai.Diagnostics;

namespace MajdataEdit_NeoX.Managers.TextMarkers;

/// <summary>VSCode 编辑器 squiggle 配色（editorError/Warning/Info.foreground），亮暗各一套。</summary>
public static class DiagnosticPalette
{
    // 抄自 VSCode 默认主题：dark 是 Dark Modern 那组，light 是 Light Modern 那组
    private static readonly Palette Dark = new(Color.Parse("#F14C4C"), Color.Parse("#CCA700"), Color.Parse("#59A4F9"));
    private static readonly Palette Light = new(Color.Parse("#E51400"), Color.Parse("#BF8803"), Color.Parse("#0063D3"));

    /// <summary>按严重级别取色，未知级别按 Information 处理。</summary>
    public static Color Of(SimaiDiagnosticSeverity severity)
    {
        var palette = Current;
        return severity switch
        {
            SimaiDiagnosticSeverity.Error => palette.Error,
            SimaiDiagnosticSeverity.Warning => palette.Warning,
            _ => palette.Info,
        };
    }

    /// <summary>字符串版（XAML 转换器用），避免转换器依赖枚举成员名。</summary>
    public static Color OfString(string? severity)
    {
        var palette = Current;
        return severity switch
        {
            "Error" => palette.Error,
            "Warning" => palette.Warning,
            _ => palette.Info,
        };
    }

    private static Palette Current =>
        Application.Current?.ActualThemeVariant == ThemeVariant.Light ? Light : Dark;

    private readonly struct Palette(Color error, Color warning, Color info)
    {
        public Color Error { get; } = error;
        public Color Warning { get; } = warning;
        public Color Info { get; } = info;
    }
}
