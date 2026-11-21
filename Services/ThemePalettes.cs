using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace ArtkTools.Services;

/// <summary>
/// 应用配色主题：只改品牌色相关的画笔（标题强调色、渐变、图标底座等），
/// 浅色 / 深色两套字典同时写入。主题在启动时生效，切换后需要重启应用。
/// </summary>
public static class ThemePalettes
{
    public sealed record Palette(string Id, string Name, Color Start, Color End);

    public static readonly IReadOnlyList<Palette> All = new Palette[]
    {
        new("violet", "紫夜（默认）", Color.FromArgb(255, 0x6C, 0x4C, 0xF1), Color.FromArgb(255, 0x22, 0xB8, 0xCF)),
        new("ocean", "海洋", Color.FromArgb(255, 0x25, 0x63, 0xEB), Color.FromArgb(255, 0x06, 0xB6, 0xD4)),
        new("forest", "森林", Color.FromArgb(255, 0x15, 0x9E, 0x4F), Color.FromArgb(255, 0x84, 0xCC, 0x16)),
        new("sunset", "日落", Color.FromArgb(255, 0xEA, 0x58, 0x0C), Color.FromArgb(255, 0xF5, 0x9E, 0x0B)),
        new("rose", "玫瑰", Color.FromArgb(255, 0xDB, 0x27, 0x77), Color.FromArgb(255, 0x8B, 0x5C, 0xF6)),
    };

    public static Palette Get(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>把主题色写进 App.xaml 的 ThemeDictionaries（Default = 浅色，Dark = 深色）。</summary>
    public static void Apply(string? id)
    {
        if (Application.Current?.Resources is not { } resources)
        {
            return;
        }

        Palette palette = Get(id);

        if (resources.ThemeDictionaries.TryGetValue("Default", out object? lightValue)
            && lightValue is ResourceDictionary light)
        {
            Fill(light, palette, dark: false);
        }

        if (resources.ThemeDictionaries.TryGetValue("Dark", out object? darkValue)
            && darkValue is ResourceDictionary dark)
        {
            Fill(dark, palette, dark: true);
        }
    }

    private static void Fill(ResourceDictionary target, Palette palette, bool dark)
    {
        Color start = dark ? Lighten(palette.Start, 0.30) : palette.Start;
        Color end = dark ? Lighten(palette.End, 0.20) : palette.End;

        target["BrandBrush"] = new SolidColorBrush(start);
        target["BrandGradientBrush"] = MakeGradient(start, end);
        target["HeroWashBrush"] = MakeWash(start, end);
        target["ChartLineBrush"] = MakeGradient(start, end);
        target["ChartAreaBrush"] = MakeArea(start);
        target["IconTileBrush"] = new SolidColorBrush(WithAlpha(start, dark ? (byte)0x1F : (byte)0x14));

        // 顺带把系统强调色相关的几个画笔指到主题色，让强调按钮、开关、导航选中条跟随主题
        target["AccentFillColorDefaultBrush"] = new SolidColorBrush(start);
        target["AccentFillColorSecondaryBrush"] = new SolidColorBrush(Lighten(start, 0.08));
        target["AccentFillColorTertiaryBrush"] = new SolidColorBrush(Lighten(start, 0.18));
        target["NavigationViewSelectionIndicatorForeground"] = new SolidColorBrush(start);
    }

    private static LinearGradientBrush MakeGradient(Color start, Color end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };

        brush.GradientStops.Add(new GradientStop { Color = start, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = end, Offset = 1 });
        return brush;
    }

    private static LinearGradientBrush MakeWash(Color start, Color end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };

        brush.GradientStops.Add(new GradientStop { Color = WithAlpha(start, 0x29), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = WithAlpha(end, 0x0A), Offset = 0.6 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 1 });
        return brush;
    }

    private static LinearGradientBrush MakeArea(Color start)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };

        brush.GradientStops.Add(new GradientStop { Color = WithAlpha(start, 0x4D), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = WithAlpha(start, 0x00), Offset = 1 });
        return brush;
    }

    private static Color Lighten(Color color, double amount)
    {
        byte Mix(byte value) => (byte)Math.Clamp(value + (255 - value) * amount, 0, 255);
        return Color.FromArgb(255, Mix(color.R), Mix(color.G), Mix(color.B));
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);
}
