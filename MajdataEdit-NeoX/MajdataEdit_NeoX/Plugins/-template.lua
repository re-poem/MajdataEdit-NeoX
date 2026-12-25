-- Bundled reference script, overwritten on every launch. Add your own .lua file for custom plugins.
-- 文件名以 '-' 开头的插件将不会被读取
-- Plugins whose file name starts with '-' are never loaded

local function strip_hold(text)
    return (string.gsub(text, 'h', ''))
end

-- 文件必须返回一个数组，每个元素是一个菜单动作，数组顺序就是「编辑」菜单里的顺序。
-- 每个动作：Process 处理函数（必填）/ NameKey 或 Name（二选一）/ Icon 图标表达式（可选）/ Gesture 快捷键表达式（可选）
-- The file must return an array; each element is one menu action, and the array order is the order in the Edit menu.
-- Per action: Process (required) / NameKey or Name / Icon (optional SVG path expression) / Gesture (optional text)

-- Icon SVG path format: https://docs.avaloniaui.net/docs/graphics-animation/shapes-and-geometries#path-mini-language
-- Gesture string format: https://docs.avaloniaui.net/docs/input-interaction/keyboard-and-hotkeys#gesture-string-format
-- Gesture exceptions (undocumented; see https://github.com/AvaloniaUI/Avalonia/blob/master/src/Avalonia.Base/Input/KeyGesture.cs):
-- only '+' '-' '.' ',' are aliases; ';' = OemSemicolon, "'" = OemQuotes, digits = D0..D9, other keys see https://docs.avaloniaui.net/api/avalonia/input/key; write 'Ctrl++' not 'Ctrl + +'
return {
    -- 本地化键只能在已有 LangKeys 里选，找不到就写 Name；Icon / Gesture 留空表示没有
    -- Localization keys must already exist in LangKeys, otherwise use Name; empty Icon / Gesture means none
    { Process = strip_hold, Name = 'Strip Hold', Icon = '', Gesture = '' },
}
