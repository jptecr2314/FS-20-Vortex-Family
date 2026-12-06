using System;

namespace Japensou.NuclearOption.VortexConventional
{
    internal sealed class Fs20VariantOverlayLayout
    {
        internal float X, Y, Width, Height, TileWidth, RowHeight;
        internal const float Margin = 16f, Gap = 6f, Padding = 6f;

        internal static int Columns(int count) => (count + 1) / 2;

        internal static Fs20VariantOverlayLayout Fit(float left, float bottom, float right, float top,
            float tileLeft, float tileRight, float tileTop, int count, float tileWidth = 60, float tileHeight = 60)
        {
            if (count < 1 || right - left < 180 || top - bottom < 180)
                throw new ArgumentException("Variant overlay canvas is too small.");

            int columns = Columns(count);
            int rows = Math.Min(count, 2);
            float horizontalSpacing = 2 * Padding + Gap * (columns - 1);
            float verticalSpacing = 2 * Padding + Gap * (rows - 1);
            float width = Math.Min(columns * tileWidth + horizontalSpacing, right - left - 2 * Margin);
            float height = Math.Min(rows * tileHeight + verticalSpacing, top - bottom - 2 * Margin);
            float x = tileRight + 2 * Padding;
            if (x + width > right - Margin)
                x = tileLeft - 2 * Padding - width;
            x = Math.Max(left + Margin, Math.Min(right - Margin - width, x));
            float y = Math.Max(bottom + Margin + height, Math.Min(top - Margin, tileTop));
            return new Fs20VariantOverlayLayout
            {
                X = x,
                Y = y,
                Width = width,
                Height = height,
                TileWidth = (width - horizontalSpacing) / columns,
                RowHeight = (height - verticalSpacing) / rows
            };
        }

        internal float ColumnLeft(int column) => Padding + column * (TileWidth + Gap);
        internal float RowTop(int row) => Padding + row * (RowHeight + Gap);
    }
}
