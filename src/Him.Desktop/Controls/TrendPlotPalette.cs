namespace Him.Desktop.Controls
{
    public static class TrendPlotPalette
    {
        private static readonly string[] COLORS =
        {
            "#2F66A0",
            "#C0392B",
            "#2E7D5B",
            "#B7791F",
            "#7B4FA0",
            "#D35400",
            "#1F8A9E",
            "#8C6D46"
        };

        public static ScottPlot.Color GetColor(int index)
        {
            var normalized = ((index % COLORS.Length) + COLORS.Length) % COLORS.Length;
            return ScottPlot.Color.FromHex(COLORS[normalized]);
        }
    }
}
