using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using VoiceDiary.Services;

namespace VoiceDiary.Views;

public sealed class MemoryWave : Control
{
    private byte[] _peaks = Array.Empty<byte>();
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<MemoryWave,double>(nameof(Progress));
    public double Progress { get => GetValue(ProgressProperty); set => SetValue(ProgressProperty,value); }
    static MemoryWave() => AffectsRender<MemoryWave>(ProgressProperty);

    protected override async void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _peaks = Array.Empty<byte>();
        InvalidateVisual();
        if (DataContext is not MemoryCard card) return;
        try
        {
            var peaks = await TimelineStore.Shared.PeaksAsync(card.Key);
            if (!ReferenceEquals(DataContext,card)) return;
            _peaks = peaks;
            InvalidateVisual();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }

    public override void Render(DrawingContext c)
    {
        var n = Math.Min(_peaks.Length,(int)(Bounds.Width/6));
        for (int i=0;i<n;i++)
        {
            var h = 3 + _peaks[i*_peaks.Length/n] / 255d * (Bounds.Height-4);
            c.DrawRectangle(i*100d/n < Progress ? Brushes.DodgerBlue : Brushes.LightSlateGray,
                null,new Rect(i*Bounds.Width/n,(Bounds.Height-h)/2,3,h),1.5,1.5);
        }
    }
}
