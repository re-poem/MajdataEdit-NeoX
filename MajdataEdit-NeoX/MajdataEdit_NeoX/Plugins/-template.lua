-- 文件名以 '-' 开头的插件将不会被读取
-- Plugins whose file name starts with '-' are never loaded

local function strip_hold(text)
    return (string.gsub(text, 'h', ''))
end

-- 文件必须返回一个数组，每个元素是一个菜单动作，数组顺序就是「编辑」菜单里的顺序。
-- 每个动作：Process 处理函数（必填）/ NameKey 或 Name（二选一）/ Icon 图标路径表达式（可选）/
-- Gesture 快捷键文本（可选，加载时解析成按键组合）
-- The file must return an array; each element is one menu action, and the array order is the order in the Edit menu.
-- Per action: Process (required) / NameKey or Name / Icon (optional SVG path expression) / Gesture (optional text)
return {
    -- Icon 写法同 SVG path（StreamGeometry 内容）；Gesture 走 KeyGesture.Parse，键名取 Key 枚举
    -- Icon takes an SVG path expression; Gesture is parsed by KeyGesture.Parse, key names come from the Key enum
    -- { Process = strip_hold, NameKey = 'Gui_Cancel', Icon = 'M480-80 310-250l57-57 73 73Z', Gesture = 'Ctrl + Shift + H' },
    -- 分号/引号/数字这类符号没有单字符别名：';' -> OemSemicolon，'\'' -> OemQuotes，1 -> D1
    -- Symbols have no single-character alias: ';' -> OemSemicolon, '\'' -> OemQuotes, 1 -> D1

    -- 本地化键只能在已有 LangKeys 里选，找不到就写 Name；Icon / Gesture 留空表示没有
    -- Localization keys must already exist in LangKeys, otherwise use Name; empty Icon / Gesture means none
    { Process = strip_hold, Name = 'Strip Hold', Icon = '', Gesture = '' },
}
