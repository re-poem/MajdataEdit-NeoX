using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.TextMate;
using MajdataEdit_NeoX.Base;
using MajdataEdit_NeoX.Managers.TextMarkers;
using MajdataEdit_NeoX.Models.Fumen;
using MajdataEdit_NeoX.Services;
using MajdataEdit_NeoX.Types.EmbeddedResource;
using MajSimai.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using TextMateSharp.Grammars;

namespace MajdataEdit_NeoX.Views;

public partial class FumenEditorView : UserControl, IEditorService
{
    public FumenEditorView()
    {
        InitializeComponent();

        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.EnableTextDragDrop = true;
        InputMethod.SetIsInputMethodEnabled(Editor.TextArea, false);

        var install = TextMate.InstallTextMate(Editor, _registryOptions);
        install.SetGrammar(SimaiRegistryOptions.ScopeName);
        _textMate = install;
        ApplyEditorTheme();
        // FluentTheme 的亮暗切换不会带上 TextMate 主题，这里自己跟；
        ((IThemeVariantHost)this).ActualThemeVariantChanged += (_, _) => ApplyEditorTheme();
        // 挂到树上前 ActualThemeVariant 可能还是 Default，附上去后再刷一次
        AttachedToVisualTree += (_, _) => ApplyEditorTheme();

        Editor.TextArea.TextEntered += TextArea_TextEntered;
        Editor.TextArea.AddHandler(KeyDownEvent, TextArea_PreviewKeyDown, RoutingStrategies.Tunnel);

        Editor.TextArea.Caret.PositionChanged += (_, _) => CaretOffset = Editor.TextArea.Caret.Offset;

        Editor.TextArea.AddHandler(PointerWheelChangedEvent, TextArea_PointerWheelChanged, RoutingStrategies.Tunnel);

        // 诊断下划线：marker 服务跟文档绑定，外部换 Fumen 时随新文档重建
        AttachMarkerManager(Editor.Document);
        Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => CloseMarkerToolTip();
        Editor.TextArea.PointerMoved += TextArea_PointerMoved;
        Editor.TextArea.PointerExited += (_, _) => CloseMarkerToolTip();
    }


    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DiagnosticsProperty)
            RebuildMarkers();
        else if (change.Property == EditorFontSizeProperty)
            Editor.FontSize = EditorFontSize;
        else if (change.Property == CaretOffsetProperty)
        {
            if (Editor.TextArea.Caret.Offset != CaretOffset)
            {
                Editor.TextArea.Caret.Offset = Math.Clamp(CaretOffset,
                    0, Editor.Document.TextLength);
                Editor.TextArea.Caret.BringCaretToView();
                Editor.TextArea.Caret.Show();
            }
        }
        else if (change.Property == FumenProperty)
        {
            if (_pushing) return;

            var text = Fumen ?? string.Empty;
            // 重挂视觉树/布局变还会让绑定重放同一个值，内容没变就别重建：
            // 重建会连带废掉撤销栈、选区、滚动和 caret。
            if (_doc is not null && ReferenceEquals(Editor.Document, _doc) && _doc.Text == text)
                return;

            // 外部换了谱面：整个文档重建，别让编辑器原地改文本
            var caret = Editor.TextArea.Caret.Offset;
            _doc?.TextChanged -= OnDocChanged;
            _doc = new TextDocument(text);
            Editor.Document = _doc;
            _doc.TextChanged += OnDocChanged;
            // 文档换了，marker 服务也得跟着换（旧服务绑定在旧文档上）
            AttachMarkerManager(_doc);
            // 换文档会把 caret 打到 0，并连带把 0 写回 CaretOffset，挪回原处
            Editor.TextArea.Caret.Offset = Math.Clamp(caret, 0, _doc.TextLength);
        }
    }

    // 编辑器内改了：写回 Fumen
    private void OnDocChanged(object? s, EventArgs e)
    {
        _pushing = true;
        try
        {
            Fumen = _doc!.Text;
        }
        finally
        {
            _pushing = false;
        }
    }


    [GeneratedStyledProperty(DefaultBindingMode = BindingMode.TwoWay)]
    public partial string? Fumen { get; set; }


    [GeneratedStyledProperty(DefaultBindingMode = BindingMode.OneWay)]
    public partial IReadOnlyList<SimaiDiagnostic>? Diagnostics { get; set; }

    [GeneratedStyledProperty(DefaultBindingMode = BindingMode.TwoWay)]
    public partial double EditorFontSize { get; set; }

    [GeneratedStyledProperty(DefaultBindingMode = BindingMode.TwoWay)]
    public partial bool WordWrap { get; set; }

    [GeneratedStyledProperty(DefaultBindingMode = BindingMode.TwoWay)]
    public partial int CaretOffset { get; set; }


    private readonly SimaiRegistryOptions _registryOptions = new();
    private readonly TextMate.Installation _textMate;

    private TextDocument? _doc;
    private bool _pushing;


    private TextMarkerManager _markerManager = null!;
    private ITextMarker? _tooltipMarker;



    private void AttachMarkerManager(TextDocument doc)
    {
        _markerManager?.RemoveFromTextView(Editor.TextArea.TextView);
        _markerManager = new TextMarkerManager(doc);
        _markerManager.AddToTextView(Editor.TextArea.TextView);
        RebuildMarkers();
    }

    // 按最新一份诊断重建全部下划线；同一位置的多条诊断合并到一个 marker 的 tooltip 里。
    // SimaiDiagnostic 只带 1-based 的 Line/Column 和出错内容 Content，没有偏移量，
    // 这里换算成文档 offset，Content 能对上就按它的长度画，对不上至少画一个字符。
    private void RebuildMarkers()
    {
        if (_markerManager is null) return;
        CloseMarkerToolTip();
        _markerManager.RemoveAll();

        var doc = Editor.Document;
        var diagnostics = Diagnostics;
        if (diagnostics is null) return;

        foreach (var group in diagnostics
            .Select(d => (Diag: d, Offset: LineColumnToOffset(doc, d.Line, d.Column)))
            .Where(t => t.Offset >= 0)
            .GroupBy(t => t.Offset))
        {
            var offset = group.Key;
            var first = group.First().Diag;
            var len = 1;
            if (!string.IsNullOrEmpty(first.Content) &&
                offset + first.Content.Length <= doc.TextLength &&
                doc.GetText(offset, first.Content.Length) == first.Content)
            {
                len = first.Content.Length;
            }

            var marker = _markerManager.Create(offset, len);
            marker.MarkerType = TextMarkerType.SquigglyUnderline;
            marker.MarkerColor = DiagnosticPalette.Of(first.Severity);
            marker.ToolTip = string.Join("\n", group.Select(t => t.Diag.Message));
        }
    }

    // 行列（1-based，列允许指向行尾）转 offset；行越界返回 -1
    private static int LineColumnToOffset(TextDocument doc, int line, int column)
    {
        if (line < 1 || line > doc.LineCount)
            return -1;
        var docLine = doc.GetLineByNumber(line);
        return docLine.Offset + Math.Clamp(column, 1, docLine.Length + 1) - 1;
    }

    // 悬停到带下划线的文本上时弹出 tooltip
    private void TextArea_PointerMoved(object? sender, PointerEventArgs e)
    {
        var textView = Editor.TextArea.TextView;
        var marker = HitTestMarker(e.GetPosition(textView));
        if (ReferenceEquals(marker, _tooltipMarker))
            return;

        _tooltipMarker = marker;
        if (marker is null)
        {
            ToolTip.SetIsOpen(textView, false);
            return;
        }
        ToolTip.SetTip(textView, marker.ToolTip);
        ToolTip.SetShowDelay(textView, 0);
        ToolTip.SetIsOpen(textView, true);
    }

    private ITextMarker? HitTestMarker(Point pos)
    {
        if (Editor.TextArea.TextView.GetPosition(pos) is not { } position)
            return null;
        var offset = LineColumnToOffset(Editor.Document, position.Line, position.Column);
        if (offset < 0)
            return null;
        return _markerManager.GetMarkersAtOffset(offset).FirstOrDefault();
    }

    private void CloseMarkerToolTip()
    {
        ToolTip.SetIsOpen(Editor.TextArea.TextView, false);
        _tooltipMarker = null;
    }


    // 换 TextMate 主题；顺带把主题里编辑器自身那几笔颜色（没被 token 命中的字符、行号）也刷上
    private void ApplyEditorTheme()
    {
        var dark = ActualThemeVariant != ThemeVariant.Light;
        _textMate.SetTheme(Types.EmbeddedResource.Theme.Get(dark ? Types.EmbeddedResource.Theme.Kind.Dark : Types.EmbeddedResource.Theme.Kind.Light));

        if (ThemeBrush("editor.foreground") is { } foreground)
        {
            Editor.Foreground = foreground;
            Editor.TextArea.Foreground = foreground;
        }
        if (ThemeBrush("editorLineNumber.foreground") is { } lineNumbers)
            Editor.LineNumbersForeground = lineNumbers;

        // 诊断下划线也是按亮暗取色，换主题后要按新色重画
        RebuildMarkers();
    }

    private IBrush? ThemeBrush(string key) =>
        _textMate.TryGetThemeColor(key, out var value) && TryParseVscodeColor(value, out var color)
            ? new ImmutableSolidColorBrush(color)
            : null;

    // VSCode 把 alpha 写在末尾（#RRGGBBAA / #RGBA），Avalonia 认的是开头（#AARRGGBB / #ARGB）
    private static bool TryParseVscodeColor(string value, out Color color)
    {
        var hex = value.StartsWith('#') ? value[1..] : value;
        var shift = hex.Length switch
        {
            8 => 2,
            4 => 1,
            _ => 0,
        };
        if (shift > 0)
            hex = hex[^shift..] + hex[..^shift];
        return Color.TryParse("#" + hex, out color);
    }


    // Completion
    void TextArea_TextEntered(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text)) return;
        var items = Completions.Get(e.Text);
        if (items.Length == 0) return;

        var window = new CompletionWindow(Editor.TextArea);
        foreach (var item in items)
            window.CompletionList.CompletionData.Add(item);
        window.Show();
    }

    // 接管狗屎 AvaloniaEdit 的部分按键行为
    private void TextArea_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var area = Editor.TextArea;
        var hasCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var hasShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down))
            return;

        if (!hasShift && !area.Selection.IsEmpty)
        {
            // 无 Shift 的方向键先把选区塌缩到对应的边界：左/上取起点，右/下取终点
            var segment = area.Selection.SurroundingSegment;
            area.Caret.Offset = e.Key is Key.Left or Key.Up ? segment.Offset : segment.EndOffset;
            area.ClearSelection();
            e.Handled = true;
        }
        else if (hasCtrl)
        {
            ExecuteKey((hasShift, e.Key) switch
            {
                (false, Key.Left) => EditingCommands.MoveLeftByCharacter,
                (false, Key.Right) => EditingCommands.MoveRightByCharacter,
                (false, Key.Up) => EditingCommands.MoveUpByLine,
                (false, _) => EditingCommands.MoveDownByLine,
                (true, Key.Left) => EditingCommands.SelectLeftByCharacter,
                (true, Key.Right) => EditingCommands.SelectRightByCharacter,
                (true, Key.Up) => EditingCommands.SelectUpByLine,
                _ => EditingCommands.SelectDownByLine,
            }, area, e);
            e.Handled = true;
        }

        area.Caret.BringCaretToView();
    }
    private static void ExecuteKey(AvaloniaEdit.RoutedCommand command, TextArea area, KeyEventArgs e)
    {
        if (!command.CanExecute(null, area))
            return;

        command.Execute(null, area);
        e.Handled = true;
    }


    private void TextArea_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;

        EditorFontSize = Math.Clamp(EditorFontSize + Math.Sign(e.Delta.Y), 1, 100);
        e.Handled = true;
    }


    public string GetSelectedText() => Editor.SelectedText;
    public void SetSelectedText(string value) => Editor.SelectedText = value;
}
