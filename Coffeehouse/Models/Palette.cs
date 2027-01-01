using Microsoft.Maui.Graphics;

namespace Coffeehouse.Models
{
    /// <summary>
    /// Theme-aware colors for models that pick a color in code. They match the tokens in
    /// Resources/Styles/Colors.xaml; keep the two in step.
    /// </summary>
    public static class Palette
    {
        private static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;

        public static Color Accent => Color.FromArgb(IsDark ? "#DDB07A" : "#8C6239");
        public static Color Success => Color.FromArgb(IsDark ? "#5CC98A" : "#1E7D45");
        public static Color Danger => Color.FromArgb(IsDark ? "#F2837A" : "#C4352B");
        public static Color Outline => Color.FromArgb(IsDark ? "#35302A" : "#E6E0D8");
        public static Color TextSecondary => Color.FromArgb(IsDark ? "#A8A098" : "#6B645C");

        /// <summary>Fill behind a chosen Yes; white text stays readable on it in both themes.</summary>
        public static Color SuccessFill => Color.FromArgb("#1E7D45");

        /// <summary>Fill behind a chosen No; white text stays readable on it in both themes.</summary>
        public static Color DangerFill => Color.FromArgb("#C4352B");
    }
}
