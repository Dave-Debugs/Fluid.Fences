using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopFences.Core.Theming
{
    public static class ThemeEngine
    {
        public static ThemeDefinition? Current { get; private set; }

        public static event EventHandler<ThemeDefinition>? ThemeApplied;

        private static DispatcherTimer? _transitionTimer;
        private static readonly HashSet<string> _appliedCustomTokens = new(StringComparer.Ordinal);

        private readonly record struct TokenPair(string ColorKey, string BrushKey);

        private static readonly (Func<ThemeColors, string?> Get, TokenPair[] Keys)[] ColorMap =
        [
            (c => c.Primary,             [Pair("CustomPrimaryColor")]),
            (c => c.PrimaryHover,        [Pair("CustomPrimaryHoverColor")]),
            (c => c.PrimaryPressed,      [Pair("CustomPrimaryPressedColor")]),
            (c => c.Secondary,           [Pair("CustomSecondaryColor")]),
            (c => c.Accent,              [Pair("CustomAccentColor")]),

            (c => c.Background,          [Pair("CustomBackgroundColor")]),
            (c => c.Surface,             [Pair("CustomSurfaceColor")]),
            (c => c.SurfaceSubtle,       [Pair("CustomSurfaceSubtleColor")]),
            (c => c.SurfaceHover,        [Pair("CustomSurfaceHoverColor")]),
            (c => c.SurfaceSelected,     [Pair("CustomSurfaceSelectedColor")]),
            (c => c.Header,              [Pair("CustomHeaderColor")]),

            (c => c.Border,              [Pair("CustomBorderColor")]),
            (c => c.BorderSubtle,        [Pair("CustomBorderSubtleColor")]),
            (c => c.FocusRing,           [Pair("CustomFocusRingColor")]),

            (c => c.TextPrimary,         [Pair("CustomTextPrimaryColor"), Pair("CustomFontColor")]),
            (c => c.TextSecondary,       [Pair("CustomTextSecondaryColor"), Pair("CustomSecondaryFontColor")]),
            (c => c.TextDisabled,        [Pair("CustomTextDisabledColor")]),
            (c => c.TextOnAccent,        [Pair("CustomTextOnAccentColor")]),
            (c => c.Glyph,               [Pair("CustomGlyphColor")]),
            (c => c.GlyphHover,          [Pair("CustomGlyphHoverColor")]),

            (c => c.Success,             [Pair("CustomSuccessColor")]),
            (c => c.Error,               [Pair("CustomErrorColor")]),
            (c => c.Warning,             [Pair("CustomWarningColor")]),
            (c => c.Info,                [Pair("CustomInfoColor")]),

            (c => c.SelectionFill,       [Pair("CustomSelectionFillColor")]),
            (c => c.SelectionStroke,     [Pair("CustomSelectionStrokeColor")]),
            (c => c.DropTarget,          [Pair("CustomDropTargetColor")]),
            (c => c.ScrollThumb,         [Pair("CustomScrollThumbColor")]),
            (c => c.ScrollThumbHover,    [Pair("CustomScrollThumbHoverColor")]),
            (c => c.ScrollThumbActive,   [Pair("CustomScrollThumbActiveColor")]),
        ];

        private static TokenPair Pair(string colorKey) =>
            new(colorKey, string.Concat(colorKey.AsSpan(0, colorKey.Length - 5), "Brush"));

        public static void Apply(ThemeDefinition theme, bool animate = false)
        {
            ArgumentNullException.ThrowIfNull(theme);
            if (Application.Current is null) return;

            if (!Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.Invoke(() => Apply(theme, animate));
                return;
            }

            StopTransition();

            bool canAnimate = animate
                              && Current is not null
                              && !IsReducedMotion()
                              && GetTransitionMs(theme) > 0;

            if (canAnimate)
            {
                AnimateTo(theme);
            }
            else
            {
                WriteTokens(theme);
                Commit(theme);
            }
        }

        public static bool IsReducedMotion()
        {
            try { return !SystemParameters.ClientAreaAnimation; }
            catch { return false; }
        }

        public static TimeSpan ScaleDuration(double milliseconds)
        {
            if (IsReducedMotion()) return TimeSpan.Zero;
            double scale = Current?.Motion?.SpeedMultiplier ?? 1.0;
            if (scale <= 0) return TimeSpan.Zero;
            return TimeSpan.FromMilliseconds(milliseconds * scale);
        }

        private static void SetColorAndBrush(ResourceDictionary res, TokenPair pair, Color color)
        {
            res[pair.ColorKey] = color;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            res[pair.BrushKey] = brush;
        }

        private static void WriteTokens(ThemeDefinition theme)
        {
            var res = Application.Current.Resources;
            var fallback = ThemeDefinition.Fallback;
            var colors = theme.Colors ?? fallback.Colors;
            var shape = theme.Shape ?? fallback.Shape;
            var typography = theme.Typography ?? fallback.Typography;
            var motion = theme.Motion ?? fallback.Motion;

            foreach (var (get, keys) in ColorMap)
            {
                string? raw = get(colors) ?? get(fallback.Colors);
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (!TryParseColor(raw, out Color color)) continue;

                foreach (TokenPair pair in keys) SetColorAndBrush(res, pair, color);
            }

            WriteNonColorTokens(res, theme, shape, typography, motion, fallback);
            ApplyBaseTheme(theme);
        }

        private static void WriteNonColorTokens(
            ResourceDictionary res,
            ThemeDefinition theme,
            ThemeShape shape,
            ThemeTypography typography,
            ThemeMotion motion,
            ThemeDefinition fallback)
        {
            double r = shape.CornerRadius ?? fallback.Shape.CornerRadius ?? 8.0;
            res["CustomCornerRadius"] = new CornerRadius(Clamp(r, 0, 32));

            double rs = shape.CornerRadiusSmall ?? fallback.Shape.CornerRadiusSmall ?? 4.0;
            res["CustomCornerRadiusSmall"] = new CornerRadius(Clamp(rs, 0, 32));

            double bt = shape.BorderThickness ?? fallback.Shape.BorderThickness ?? 1.0;
            res["CustomBorderThickness"] = Clamp(bt, 0, 8);

            double so = shape.ShadowOpacity ?? fallback.Shape.ShadowOpacity ?? 0.35;
            res["CustomShadowOpacity"] = Clamp(so, 0, 1);

            double sb = shape.ShadowBlurRadius ?? fallback.Shape.ShadowBlurRadius ?? 16.0;
            res["CustomShadowBlurRadius"] = Clamp(sb, 0, 64);

            double sd = shape.ShadowDepth ?? fallback.Shape.ShadowDepth ?? 2.0;
            res["CustomShadowDepth"] = Clamp(sd, 0, 32);

            string fontFamily = !string.IsNullOrWhiteSpace(typography.FontFamily)
                ? typography.FontFamily!
                : (fallback.Typography.FontFamily ?? "Segoe UI Variable Text, Segoe UI Variable, Segoe UI, Arial");
            try { res["CustomFontFamily"] = new FontFamily(fontFamily); }
            catch { }

            string monoFontFamily = !string.IsNullOrWhiteSpace(typography.MonospaceFontFamily)
                ? typography.MonospaceFontFamily!
                : (fallback.Typography.MonospaceFontFamily ?? "Cascadia Mono, Consolas, Courier New");
            try { res["CustomMonospaceFontFamily"] = new FontFamily(monoFontFamily); }
            catch { }

            double fs = typography.Scale ?? fallback.Typography.Scale ?? 1.0;
            res["CustomFontScale"] = Clamp(fs, 0.8, 1.5);

            res["TitleFontWeight"] = ParseFontWeight(typography.TitleWeight ?? fallback.Typography.TitleWeight);

            double ms = motion.SpeedMultiplier ?? fallback.Motion.SpeedMultiplier ?? 1.0;
            res["CustomMotionScale"] = Clamp(ms, 0, 3);

            int tms = motion.ThemeTransitionMs ?? fallback.Motion.ThemeTransitionMs ?? 180;
            res["CustomThemeTransitionMs"] = Math.Max(0, tms);

            res["RollUpStyle"] = motion.RollUpStyle ?? fallback.Motion.RollUpStyle ?? "Glass";

            foreach (string staleKey in _appliedCustomTokens)
            {
                res.Remove(staleKey);
            }
            _appliedCustomTokens.Clear();

            if (theme.CustomTokens is not null)
            {
                foreach (var kv in theme.CustomTokens)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                    if (!kv.Key.StartsWith("CustomToken.", StringComparison.Ordinal)) continue;
                    if (res.Contains(kv.Key) && res[kv.Key] is not (string or Color)) continue;
                    if (TryParseColor(kv.Value, out Color c)) res[kv.Key] = c;
                    else res[kv.Key] = kv.Value;
                    _appliedCustomTokens.Add(kv.Key);
                }
            }
        }

        private static FontWeight ParseFontWeight(string? weight)
        {
            if (string.IsNullOrWhiteSpace(weight)) return FontWeights.SemiBold;
            return weight.Trim().ToLowerInvariant() switch
            {
                "thin" => FontWeights.Thin,
                "extralight" or "ultralight" => FontWeights.ExtraLight,
                "light" => FontWeights.Light,
                "normal" or "regular" => FontWeights.Normal,
                "medium" => FontWeights.Medium,
                "semibold" or "demibold" => FontWeights.SemiBold,
                "bold" => FontWeights.Bold,
                "extrabold" or "ultrabold" => FontWeights.ExtraBold,
                "black" or "heavy" => FontWeights.Black,
                _ => FontWeights.SemiBold
            };
        }

        private static void ApplyBaseTheme(ThemeDefinition theme)
        {
            try
            {
                bool wantLight = string.Equals(theme.BaseTheme, "Light", StringComparison.OrdinalIgnoreCase);
                var target = wantLight
                    ? Wpf.Ui.Appearance.ApplicationTheme.Light
                    : Wpf.Ui.Appearance.ApplicationTheme.Dark;

                if (Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() != target)
                {
                    Wpf.Ui.Appearance.ApplicationThemeManager.Apply(target, updateAccent: false);
                }

                string? accentRaw = theme.Colors?.Accent ?? ThemeDefinition.Fallback.Colors.Accent;
                if (TryParseColor(accentRaw, out Color accent))
                {
                    Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(accent, target);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ThemeEngine] Base theme switch failed: {ex.Message}");
            }
        }

        private static void Commit(ThemeDefinition theme)
        {
            Current = theme;
            ThemeApplied?.Invoke(null, theme);
        }

        private static void AnimateTo(ThemeDefinition target)
        {
            var res = Application.Current.Resources;
            var fallback = ThemeDefinition.Fallback;
            int durationMs = GetTransitionMs(target);
            var targetColors = target.Colors ?? fallback.Colors;

            var lerps = new List<(TokenPair Pair, SolidColorBrush Brush, Color From, Color To)>(32);
            foreach (var (get, keys) in ColorMap)
            {
                string? raw = get(targetColors) ?? get(fallback.Colors);
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (!TryParseColor(raw, out Color to)) continue;

                foreach (TokenPair pair in keys)
                {
                    if (res[pair.ColorKey] is Color from && from != to)
                        lerps.Add((pair, new SolidColorBrush(from), from, to));
                }
            }

            if (lerps.Count == 0)
            {
                WriteTokens(target);
                Commit(target);
                return;
            }

            Current = target;
            WriteNonColorTokens(
                res,
                target,
                target.Shape ?? fallback.Shape,
                target.Typography ?? fallback.Typography,
                target.Motion ?? fallback.Motion,
                fallback);
            ApplyBaseTheme(target);

            foreach (var (pair, brush, _, _) in lerps)
                res[pair.BrushKey] = brush;

            var clock = Stopwatch.StartNew();
            _transitionTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };

            _transitionTimer.Tick += (_, _) =>
            {
                double t = Math.Min(1.0, clock.Elapsed.TotalMilliseconds / durationMs);
                double eased = EaseOutCubic(t);

                foreach (var (pair, brush, from, to) in lerps)
                {
                    Color c = LerpColor(from, to, eased);
                    res[pair.ColorKey] = c;
                    UpdateTransitionBrush(res, pair.BrushKey, brush, c);
                }

                if (t >= 1.0)
                {
                    StopTransition();
                    WriteTokens(target);
                    Commit(target);
                }
            };

            _transitionTimer.Start();
        }

        internal static void UpdateTransitionBrush(
            ResourceDictionary res, string brushKey, SolidColorBrush brush, Color color)
        {
            if (!brush.IsFrozen)
            {
                brush.Color = color;
                return;
            }

            var replacement = new SolidColorBrush(color);
            replacement.Freeze();
            res[brushKey] = replacement;
        }

        private static void StopTransition()
        {
            if (_transitionTimer is null) return;
            _transitionTimer.Stop();
            _transitionTimer = null;
        }

        private static int GetTransitionMs(ThemeDefinition theme)
            => theme.Motion?.ThemeTransitionMs ?? ThemeDefinition.Fallback.Motion.ThemeTransitionMs ?? 180;

        public static bool TryParseColor(string? raw, out Color color)
        {
            color = Colors.Transparent;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            try
            {
                object? parsed = ColorConverter.ConvertFromString(raw.Trim());
                if (parsed is Color c) { color = c; return true; }
                return false;
            }
            catch { return false; }
        }

        private static Color LerpColor(Color a, Color b, double t) => Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));

        private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);

        private static double Clamp(double v, double min, double max)
            => v < min ? min : v > max ? max : v;

        public static double RelativeLuminance(Color c) => ColorSpace.RelativeLuminance(c);

        public static double ContrastRatio(Color foreground, Color background)
        {
            Color effectiveFg = foreground.A < 255
                ? ColorSpace.CompositeOver(foreground, background)
                : foreground;
            return ColorSpace.Contrast(effectiveFg, background);
        }

        public static IReadOnlyList<string> AuditContrast(ThemeDefinition theme)
        {
            var warnings = new List<string>();
            if (theme?.Colors is null) return warnings;

            Color backdrop = ColorSpace.NeutralBackdrop;
            if (TryParseColor(theme.Colors.Background, out Color bg))
                backdrop = ColorSpace.EffectiveBackdrop(bg);

            void Check(string? fg, string label, double required)
            {
                if (!TryParseColor(fg, out Color c)) return;
                double ratio = ContrastRatio(c, backdrop);
                if (ratio < required)
                    warnings.Add($"{label}: {ratio:F1}:1 below the {required:F1}:1 needed for WCAG AA.");
            }

            Check(theme.Colors.TextPrimary, "Primary text", 4.5);
            Check(theme.Colors.TextSecondary, "Secondary text", 4.5);
            Check(theme.Colors.Glyph, "Header glyphs", 3.0);
            Check(theme.Colors.FocusRing, "Focus ring", 3.0);
            Check(theme.Colors.Border, "Borders", 3.0);

            return warnings;
        }
    }
}
