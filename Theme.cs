namespace FpsOverlay;

/// <summary>一套悬浮窗配色：底板、三级文字、强调色、警示色，以及进度条底槽用的叠色（深色主题叠白、浅色主题叠黑）。</summary>
sealed record Theme(string Name, string Bg, string Text, string Muted, string Dim, string Accent, string Warn, string Hot, string Tint)
{
    public static readonly Theme[] All =
    [
        new("暗夜",   "#080A0E", "#F2F4F7", "#B4BCC8", "#5A6373", "#7CF29A", "#FFB454", "#FF6B6B", "#FFFFFF"),
        new("浅色",   "#F6F7F9", "#12151A", "#465060", "#98A1AE", "#0A7F3A", "#B45A00", "#D02A2A", "#000000"),
        new("霓虹",   "#130826", "#F5EEFF", "#BCAAE6", "#6C5B98", "#FF4FD8", "#FFD166", "#FF5C7A", "#FFFFFF"),
        new("琥珀",   "#150E03", "#FFDCA6", "#C99C5C", "#7C5C2C", "#FFB000", "#FFE566", "#FF5A3C", "#FFC870"),
        new("深海",   "#061320", "#EAF4FF", "#9FB8D0", "#4C6480", "#5CC8FF", "#FFC25C", "#FF6B6B", "#FFFFFF"),
        new("高对比", "#000000", "#FFFFFF", "#FFFFFF", "#B0B0B0", "#FFFF00", "#FFA500", "#FF4040", "#FFFFFF"),
    ];

    public static Theme Get(int index) => All[Math.Clamp(index, 0, All.Length - 1)];
}
