using System;
using System.Collections.Frozen;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace DesktopFences.Core.Theming
{
    public enum MediaHorizontalAnchor
    {
        Center,
        Right
    }

    public enum MediaFeatherMode
    {
        None,
        Left,
        HorizontalBoth,
        Top
    }

    public readonly record struct BackgroundMediaPlacement(
        double Left,
        double Top,
        double Width,
        double Height,
        Stretch Stretch,
        MediaFeatherMode FeatherMode,
        double FeatherFraction);

    public static class BackgroundMediaLayout
    {
        private static readonly FrozenSet<string> RightWeightedThemes =
            FrozenSet.ToFrozenSet(
                [
                    "abyssal-biolume",
                    "alabaster-caustics",
                    "amethyst-geode",
                    "aurora-fjord",
                    "bioluminescent-mangrove",
                    "bonsai-fireflies",
                    "celadon-incense",
                    "celestial-astrolabe",
                    "champagne-travertine",
                    "crimson-lacquer",
                    "cyber-terrarium",
                    "deep-reef-kelp",
                    "desert-dune-mirage",
                    "dichroic-obsidian",
                    "ember-hearth",
                    "emerald-conservatory",
                    "glacial-lava",
                    "horology-brass",
                    "iridescent-opal",
                    "kintsugi-noir",
                    "kyoto-matcha",
                    "liquid-mercury",
                    "lofi-neon-window",
                    "nixie-chronograph",
                    "nordic-glacier",
                    "onsen-moonlight",
                    "prismatic-caustics",
                    "rose-quartz-silk",
                    "sakura-porcelain",
                    "snowy-pine-cabin",
                    "solar-corona",
                    "sunlit-limestone",
                    "synth-monolith",
                    "velvet-amethyst",
                    "volcanic-basalt"
                ],
                StringComparer.OrdinalIgnoreCase);

        public static MediaHorizontalAnchor ResolveHorizontalAnchor(string? mediaPath, string? artworkPath)
        {
            string? source = !string.IsNullOrWhiteSpace(artworkPath) ? artworkPath : mediaPath;
            if (string.IsNullOrWhiteSpace(source))
                return MediaHorizontalAnchor.Center;

            string slug = Path.GetFileNameWithoutExtension(source.Trim());
            return RightWeightedThemes.Contains(slug)
                ? MediaHorizontalAnchor.Right
                : MediaHorizontalAnchor.Center;
        }

        public static BackgroundMediaPlacement Compute(
            double hostWidth,
            double hostHeight,
            double insetTop,
            double insetBottom,
            double insetLeft,
            double insetRight,
            double mediaWidth,
            double mediaHeight,
            MediaHorizontalAnchor horizontalAnchor)
        {
            if (hostWidth <= 0 || hostHeight <= 0 || double.IsNaN(hostWidth) || double.IsNaN(hostHeight))
                return new BackgroundMediaPlacement(0, 0, 0, 0, Stretch.Uniform, MediaFeatherMode.None, 0);

            if (mediaWidth <= 0 || mediaHeight <= 0 || double.IsNaN(mediaWidth) || double.IsNaN(mediaHeight))
            {
                mediaWidth = 16.0;
                mediaHeight = 9.0;
            }

            double mediaAspect = mediaWidth / mediaHeight;
            if (Math.Abs(mediaAspect - 1.0) <= 0.15)
                return new BackgroundMediaPlacement(0, 0, hostWidth, hostHeight, Stretch.Fill, MediaFeatherMode.None, 0);

            double bodyLeft = Math.Max(0, insetLeft);
            double bodyTop = Math.Max(0, insetTop);
            double bodyWidth = hostWidth - bodyLeft - Math.Max(0, insetRight);
            double bodyHeight = hostHeight - bodyTop - Math.Max(0, insetBottom);

            if (bodyWidth <= 1.0 || bodyHeight <= 1.0)
                return new BackgroundMediaPlacement(0, 0, 0, 0, Stretch.Uniform, MediaFeatherMode.None, 0);

            double scale = Math.Min(bodyWidth / mediaWidth, bodyHeight / mediaHeight);
            double fittedW = mediaWidth * scale;
            double fittedH = mediaHeight * scale;
            double extraX = Math.Max(0.0, bodyWidth - fittedW);
            double extraY = Math.Max(0.0, bodyHeight - fittedH);

            if (extraX > 1.0)
            {
                if (horizontalAnchor == MediaHorizontalAnchor.Right)
                {
                    double feather = Math.Clamp(Math.Min(extraX / fittedW, 0.22), 0.04, 0.22);
                    return new BackgroundMediaPlacement(
                        bodyLeft + extraX,
                        bodyTop,
                        fittedW,
                        fittedH,
                        Stretch.Uniform,
                        MediaFeatherMode.Left,
                        feather);
                }

                double centerFeather = Math.Clamp(Math.Min((extraX * 0.5) / fittedW, 0.16), 0.03, 0.16);
                return new BackgroundMediaPlacement(
                    bodyLeft + (extraX * 0.5),
                    bodyTop,
                    fittedW,
                    fittedH,
                    Stretch.Uniform,
                    MediaFeatherMode.HorizontalBoth,
                    centerFeather);
            }

            if (extraY > 1.0)
            {
                double feather = Math.Clamp(Math.Min(extraY / fittedH, 0.22), 0.04, 0.22);
                return new BackgroundMediaPlacement(
                    bodyLeft,
                    bodyTop + extraY,
                    fittedW,
                    fittedH,
                    Stretch.Uniform,
                    MediaFeatherMode.Top,
                    feather);
            }

            return new BackgroundMediaPlacement(bodyLeft, bodyTop, fittedW, fittedH, Stretch.Uniform, MediaFeatherMode.None, 0);
        }

        public static Brush? CreateFeatherMask(MediaFeatherMode mode, double featherFraction)
        {
            if (mode == MediaFeatherMode.None || featherFraction <= 0.001)
                return null;

            double f = Math.Clamp(featherFraction, 0.02, 0.45);
            LinearGradientBrush brush;

            if (mode == MediaFeatherMode.Left)
            {
                brush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0.5),
                    EndPoint = new Point(1, 0.5)
                };
                brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(102, 255, 255, 255), f * 0.4));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(217, 255, 255, 255), f * 0.78));
                brush.GradientStops.Add(new GradientStop(Colors.White, f));
                brush.GradientStops.Add(new GradientStop(Colors.White, 1.0));
            }
            else if (mode == MediaFeatherMode.HorizontalBoth)
            {
                brush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0.5),
                    EndPoint = new Point(1, 0.5)
                };
                brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(115, 255, 255, 255), f * 0.45));
                brush.GradientStops.Add(new GradientStop(Colors.White, f));
                brush.GradientStops.Add(new GradientStop(Colors.White, 1.0 - f));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(115, 255, 255, 255), 1.0 - (f * 0.45)));
                brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
            }
            else
            {
                brush = new LinearGradientBrush
                {
                    StartPoint = new Point(0.5, 0),
                    EndPoint = new Point(0.5, 1)
                };
                brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(102, 255, 255, 255), f * 0.4));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(217, 255, 255, 255), f * 0.78));
                brush.GradientStops.Add(new GradientStop(Colors.White, f));
                brush.GradientStops.Add(new GradientStop(Colors.White, 1.0));
            }

            brush.Freeze();
            return brush;
        }
    }
}
