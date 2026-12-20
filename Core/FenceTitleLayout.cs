using System;
using System.Windows;

namespace DesktopFences.Core
{
    public static class FenceTitleAlignment
    {
        public const string Left = "Left";
        public const string Center = "Center";
        public const string Right = "Right";
    }

    public readonly record struct TitleHeaderLayout(
        HorizontalAlignment HorizontalAlignment,
        TextAlignment TextAlignment,
        Thickness Margin);

    public static class FenceTitleLayout
    {
        public const double LeftInset = 25.0;
        public const double MinSideInset = 14.0;
        // Reserves room for the right-side Search (34px) + Menu (36px) buttons so centered titles align to the bar center without overlapping.
        public const double RightClearanceWithSearch = 76.0;
        public const double RightClearanceWithoutSearch = 44.0;
        public const double MinReadableTitleWidth = 72.0;

        public static string Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return FenceTitleAlignment.Left;

            ReadOnlySpan<char> trimmed = value.AsSpan().Trim();
            if (trimmed.Equals(FenceTitleAlignment.Center.AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("Centre".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return FenceTitleAlignment.Center;
            }

            if (trimmed.Equals(FenceTitleAlignment.Right.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return FenceTitleAlignment.Right;
            }

            return FenceTitleAlignment.Left;
        }

        public static TitleHeaderLayout Compute(string? alignment, bool showSearch, double availableWidth)
        {
            string normalized = Normalize(alignment);
            double rightClearance = showSearch ? RightClearanceWithSearch : RightClearanceWithoutSearch;

            switch (normalized)
            {
                case FenceTitleAlignment.Center:
                {
                    double leftMargin = rightClearance;
                    if (double.IsFinite(availableWidth) && availableWidth > 0)
                    {
                        double symmetricAvailable = availableWidth - (2.0 * rightClearance);
                        if (symmetricAvailable < MinReadableTitleWidth)
                        {
                            leftMargin = Math.Clamp(
                                availableWidth - rightClearance - MinReadableTitleWidth,
                                MinSideInset,
                                rightClearance);
                        }
                    }

                    return new TitleHeaderLayout(
                        HorizontalAlignment.Center,
                        TextAlignment.Center,
                        new Thickness(leftMargin, 0, rightClearance, 0));
                }

                case FenceTitleAlignment.Right:
                    return new TitleHeaderLayout(
                        HorizontalAlignment.Right,
                        TextAlignment.Right,
                        new Thickness(MinSideInset, 0, rightClearance, 0));

                default:
                    return new TitleHeaderLayout(
                        HorizontalAlignment.Left,
                        TextAlignment.Left,
                        new Thickness(LeftInset, 0, rightClearance, 0));
            }
        }
    }
}
