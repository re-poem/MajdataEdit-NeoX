using Avalonia.Input;
using System.Collections.Generic;

namespace MajdataEdit_NeoX.Input;

/// <summary>
/// 一条快捷键的静态描述。<see cref="FunctionKey"/> 既是本地化键,也是
/// MainViewModel 里"键 -> 命令"映射表的键;插件动作(镜像/旋转)的快捷键
/// 由插件自己声明的 Gesture 注册,这里只为它们留总览里的一行。
/// 这里只是目录,真正的全局注册由 <see cref="InputManager"/> 完成。
/// </summary>
public sealed record ShortcutDefinition(
    string FunctionKey,
    string GestureText,
    KeyGesture Gesture);

internal static class ShortcutDefinitions
{
    public static IReadOnlyList<ShortcutDefinition> All { get; } =
    [
        new("Gui_Save", "Ctrl + S", new(Key.S, KeyModifiers.Control)),

        new("Shortcut_PlayStop", "Ctrl + Shift + C", new(Key.C, KeyModifiers.Control | KeyModifiers.Shift)),
        new("Shortcut_PlayPause", "Ctrl + Shift + X", new(Key.X, KeyModifiers.Control | KeyModifiers.Shift)),
        new("Shortcut_PlayIncludeOp", "Ctrl + Shift + A", new(Key.A, KeyModifiers.Control | KeyModifiers.Shift)),

        new("Shortcut_IncreaseFontSize", "Ctrl + +", new(Key.OemPlus, KeyModifiers.Control)),
        new("Shortcut_DecreaseFontSize", "Ctrl + -", new(Key.OemMinus, KeyModifiers.Control)),

        new("Shortcut_IncreasePlaybackSpeed", "Ctrl + P", new(Key.P, KeyModifiers.Control)),
        new("Shortcut_DecreasePlaybackSpeed", "Ctrl + O", new(Key.O, KeyModifiers.Control)),

        // 以下五条只出现在快捷键总览里,注册取内置 Mirror 插件动作声明的 Gesture
        new("Gui_MirrorHorizontally", "Ctrl + J", new(Key.J, KeyModifiers.Control)),
        new("Gui_MirrorVertically", "Ctrl + K", new(Key.K, KeyModifiers.Control)),
        new("Gui_Mirror180", "Ctrl + L", new(Key.L, KeyModifiers.Control)),
        new("Gui_Rotate45", "Ctrl + ;", new(Key.OemSemicolon, KeyModifiers.Control)),
        new("Gui_RotateNeg45", "Ctrl + '", new(Key.OemQuotes, KeyModifiers.Control)),
    ];
}
