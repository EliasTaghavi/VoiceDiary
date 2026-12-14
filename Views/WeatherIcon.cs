using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VoiceDiary.Views;

public class WeatherIcon : Control
{
    private string _icon = "";
    public void Animate(string icon)
    {
        _icon = icon;
        InvalidateVisual();
    }

    private static readonly LinearGradientBrush Cloud = new()
    {
        StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
        GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.Parse("#9BC7F2"), 1) }
    };
    private static readonly Pen Ray = new(Brushes.Orange, 2.5, lineCap: PenLineCap.Round);
    private static readonly Pen Rain = new(Brushes.DodgerBlue, 2, lineCap: PenLineCap.Round);
    public override void Render(DrawingContext c)
    {
        var t = Environment.TickCount64 / 1000d;
        if (_icon is "☀️" or "🌤️")
        {
            var p = _icon == "☀️" ? new Point(31,30) : new Point(23,22);
            for (int i = 0; i < 10; i++)
            {
                var a = i * Math.PI / 5 + t * .32;
                var v = new Vector(Math.Cos(a), Math.Sin(a));
                c.DrawLine(Ray, p + v * 16, p + v * 20);
            }
            c.DrawEllipse(Brushes.Gold, Ray, p, 12, 12);
            if (_icon == "☀️") return;
        }
        if (_icon == "🌙")
        {
            c.DrawEllipse(Brushes.Goldenrod, null, new Point(27,30), 15,15);
            c.DrawEllipse(Brushes.LightYellow, null, new Point(30,28), 13,13);
            c.DrawEllipse(Brushes.Gold, null, new Point(50,12), 2, 2 + Math.Sin(t*3));
            return;
        }
        var x = 3 * Math.Sin(t * 1.4);
        if (_icon == "🌫️")
        {
            for (int i = 0; i < 4; i++)
                c.DrawRectangle(Brushes.LightSlateGray, null, new Rect(8 + x * (i%2==0 ? 1 : -1),15+i*8,44,3),2,2);
            return;
        }
        using (c.PushTransform(Matrix.CreateTranslation(x, _icon == "🌤️" ? 6 : 0)))
            c.DrawGeometry(Cloud, null, CloudShape);
        if (_icon == "⛈️")
        {
            using (c.PushOpacity(.55 + .45 * Math.Cos(t*5)))
                c.DrawGeometry(Brushes.Orange, null, Bolt);
        }
        if (_icon is "🌧️" or "❄️" or "⛈️")
            for (int i = 0; i < 5; i++)
            {
                var y = 40 + (t * 20 + i * 7) % 15;
                var p = new Point(15 + i*8 + x, y);
                if (_icon == "❄️") c.DrawEllipse(Brushes.SkyBlue, null, p, 2,2);
                else c.DrawLine(Rain, p, p + new Vector(-2,4));
            }
    }
    private static readonly Geometry CloudShape = Geometry.Parse("M16 40 A10 10 0 0 1 16 20 A14 14 0 0 1 43 21 A10 10 0 1 1 46 40 Z");
    private static readonly Geometry Bolt = Geometry.Parse("M31 32 L23 47 H30 L26 60 L42 41 H34 L39 32 Z");
}
