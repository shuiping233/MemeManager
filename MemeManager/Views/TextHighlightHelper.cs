using MemeManager.Models;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MemeManager.Views;

/// <summary>
/// TextBlock 搜索命中区间高亮助手（预览浮窗与分类搜索框共用）。
/// </summary>
public static class TextHighlightHelper
{
    public static readonly DependencyProperty SourceTextProperty =
        DependencyProperty.RegisterAttached(
            "SourceText",
            typeof(string),
            typeof(TextHighlightHelper),
            new PropertyMetadata(string.Empty, OnHighlightPropertyChanged));

    public static readonly DependencyProperty HighlightSpansProperty =
        DependencyProperty.RegisterAttached(
            "HighlightSpans",
            typeof(IReadOnlyList<MatchHighlightSpan>),
            typeof(TextHighlightHelper),
            new PropertyMetadata(null, OnHighlightPropertyChanged));

    public static string GetSourceText(DependencyObject obj)
        => (string)obj.GetValue(SourceTextProperty);

    public static void SetSourceText(DependencyObject obj, string value)
        => obj.SetValue(SourceTextProperty, value);

    public static IReadOnlyList<MatchHighlightSpan>? GetHighlightSpans(DependencyObject obj)
        => (IReadOnlyList<MatchHighlightSpan>?)obj.GetValue(HighlightSpansProperty);

    public static void SetHighlightSpans(DependencyObject obj, IReadOnlyList<MatchHighlightSpan>? value)
        => obj.SetValue(HighlightSpansProperty, value);

    private static void OnHighlightPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock tb)
            Apply(tb, GetSourceText(tb) ?? string.Empty, GetHighlightSpans(tb));
    }

    public static void Apply(TextBlock textBlock, string text, IReadOnlyList<MatchHighlightSpan>? highlights)
    {
        textBlock.Inlines.Clear();
        if (string.IsNullOrEmpty(text) || highlights == null || highlights.Count == 0)
        {
            textBlock.Text = text ?? string.Empty;
            return;
        }

        var accentBrush = ResolveAccentBrush(textBlock);
        int pos = 0;
        foreach (var span in highlights)
        {
            int start = Math.Clamp(span.Start, pos, text.Length);
            int end = Math.Clamp(span.Start + span.Length, start, text.Length);

            if (start > pos)
                textBlock.Inlines.Add(new Run { Text = text[pos..start] });

            if (end > start)
            {
                textBlock.Inlines.Add(new Run
                {
                    Text = text[start..end],
                    Foreground = accentBrush,
                    FontWeight = FontWeights.Bold
                });
            }

            pos = end;
        }

        if (pos < text.Length)
            textBlock.Inlines.Add(new Run { Text = text[pos..] });
    }

    private static Brush ResolveAccentBrush(TextBlock target)
    {
        string themeKey = target.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        if (Application.Current?.Resources.ThemeDictionaries.TryGetValue(themeKey, out var dictObj) == true
            && dictObj is ResourceDictionary dict
            && dict.TryGetValue("AccentTextFillColorPrimaryBrush", out var brushObj)
            && brushObj is Brush themedBrush)
        {
            return themedBrush;
        }

        string accentColorKey = target.ActualTheme == ElementTheme.Dark
            ? "SystemAccentColorLight2"
            : "SystemAccentColorDark1";
        if (Application.Current?.Resources.TryGetValue(accentColorKey, out var themeAccentObj) == true
            && themeAccentObj is Color themedColor)
        {
            return new SolidColorBrush(themedColor);
        }

        if (Application.Current?.Resources.TryGetValue("SystemAccentColor", out var colorObj) == true
            && colorObj is Color accentColor)
        {
            return new SolidColorBrush(accentColor);
        }

        return target.Foreground;
    }
}
