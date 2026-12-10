namespace WorkspaceHost;

internal static class PictureInPictureLayout
{
    internal static Native.Rect Fit(Native.Rect viewport, double aspect)
    {
        int availableWidth = Math.Max(1, viewport.Right - viewport.Left);
        int availableHeight = Math.Max(1, viewport.Bottom - viewport.Top);
        if (!double.IsFinite(aspect) || aspect <= 0) aspect = 16d / 9;
        int width = availableWidth;
        int height = Math.Max(1, (int)Math.Min(availableHeight, Math.Floor(width / aspect)));
        if (availableWidth / aspect > availableHeight)
            width = Math.Max(1, (int)Math.Min(availableWidth, Math.Floor(availableHeight * aspect)));
        int left = viewport.Left + (availableWidth - width) / 2;
        int top = viewport.Top + (availableHeight - height) / 2;
        return new Native.Rect { Left = left, Top = top, Right = left + width, Bottom = top + height };
    }
}
