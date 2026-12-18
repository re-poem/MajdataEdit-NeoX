-- 文件名以 '-' 开头的插件将不会被读取
-- Plugins whose file name starts with '-' are never loaded

local function strip_hold(text)
    return (string.gsub(text, 'h', ''))
end

-- 文件必须返回一个数组，每个元素是一个菜单动作，数组顺序就是「编辑」菜单里的顺序。
-- The file must return an array; each element is one menu action, and the array order is the order in the Edit menu.
return {
    -- 使用本地化键和图标（请参考 MajdataEdit-NeoX repo）
    -- Use a localization key and an icon (see the MajdataEdit-NeoX repo)
    -- { Process = strip_hold, NameKey = 'Gui_Cancel', Icon = 'mirror_h' },

    -- 本地化键/图标均无法在运行时动态添加，优先使用 Name 和空 Icon
    -- Neither localization keys nor icons can be added at runtime, so prefer Name and an empty Icon
    { Process = strip_hold, Name = 'Strip Hold', Icon = '' },
}
