using Core.Game.Rendering;
using Godot;
using Sadk.Engine;
using Sadk.Presentation.Ui;

namespace League.Client.Feel;

/// <summary>
/// The numbers that rise from what is hit: one node that writes them all, so a hit makes no node. A number stands where the hit was in
/// the world and rises on the screen while it fades.
/// </summary>
sealed partial class DamageNumbers : Control
{
    const float Seconds = 0.9f;

    // more at once cannot be read: the oldest goes
    const int Most = 40;

    sealed class Number
    {
        public Vector3 At;
        public string Text = "";
        public Color Colour;
        public int Size;
        public Vector2 Aside;
        public float Rise, Age;
    }

    readonly MatchContext c = null!;
    readonly List<Number> numbers = new();
    // numbers that have run out, for the next hits
    readonly Stack<Number> spare = new();
    readonly Font font = ThemeDB.FallbackFont;
    int made;

    public DamageNumbers() { }

    public DamageNumbers(MatchContext c)
    {
        this.c = c;
        Name = "LeagueDamage";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        ThemeTypeVariation = ThemeVariations.Hud;
        font = GetThemeFont("font", "Label");
    }

    /// <summary>
    /// A number at a point of the world, <paramref name="aside"/> from it on the screen and rising by <paramref name="rise"/> pixels.
    /// </summary>
    public void Add(Vector3 at, string text, Color colour, int size, Vector2 aside = default, float rise = 46f)
    {
        Number n;
        if (numbers.Count == Most)
        {
            n = numbers[0];
            numbers.RemoveAt(0);
        }
        else if (!spare.TryPop(out n!)) n = new Number();
        // the next one a little farther, so a row of quick hits can be read
        (n.At, n.Text, n.Colour, n.Size, n.Aside, n.Rise, n.Age) = (at, text, colour, size, aside + new Vector2(made % 3 - 1, made++ % 2) * 15f, rise, 0f);
        numbers.Add(n);
    }

    /// <summary>
    /// A frame, in the game's time.
    /// </summary>
    [HotPath]
    public void Step(float seconds)
    {
        if (numbers.Count == 0) return;
        for (int i = numbers.Count - 1; i >= 0; i--)
            if ((numbers[i].Age += seconds) >= Seconds)
            {
                spare.Push(numbers[i]);
                numbers.RemoveAt(i);
            }
        QueueRedraw();
    }

    public override void _Draw()
    {
        var camera = c.Renderer.Camera;
        // the canvas may be scaled against the window the camera draws
        var toCanvas = GetGlobalTransformWithCanvas().AffineInverse();
        foreach (var n in numbers)
        {
            if (camera.IsPositionBehind(n.At)) continue;
            float part = n.Age / Seconds;
            // up fast and slower, a little larger at the hit
            var at = toCanvas * camera.UnprojectPosition(n.At) + n.Aside + new Vector2(0, -n.Rise * (1f - (1f - part) * (1f - part)));
            int size = (int)(n.Size * (1f + 0.5f * Math.Max(0f, 1f - part * 7f)));
            float alpha = Math.Clamp((1f - part) * 2.5f, 0f, 1f);
            at.X -= font.GetStringSize(n.Text, HorizontalAlignment.Left, -1, size).X / 2f;
            DrawStringOutline(font, at, n.Text, HorizontalAlignment.Left, -1, size, 6, new Color(0.05f, 0.02f, 0f, alpha));
            DrawString(font, at, n.Text, HorizontalAlignment.Left, -1, size, n.Colour with { A = alpha });
        }
    }
}
