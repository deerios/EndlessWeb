using Endless.Designer;
using EndlessCore.VanillaAssets;
using EndlessCore.VanillaView;
using Bitmap = Endless.Designer.Bitmap;
using Canvas = Endless.Designer.Canvas;
using Size = Endless.Designer.Size;
using Text = Endless.Designer.Text;
using Textures = Endless.Designer.Textures;

namespace Endless.Web;

/// <summary>
/// Makes "Choose server" out of the title's "Exit game", because a page has nothing to exit to. What the button does is up to the host.
/// </summary>
internal sealed class ServerButton(Textures textures, Func<Text, Bitmap> write)
{
    private const string Words = "Choose server";

    /// <summary>Where the button is on its sheet: below the three others, at rest and beside it under the pointer.</summary>
    private const int Top = 3 * ScrewButton.Height;

    /// <summary>The player's own picture stays at both ends, with the screws.</summary>
    private const int End = 24;

    private static readonly Picture Buttons = new(Gfx.BeforeGame, 13);

    public GfxImage Repaint(Picture picture, GfxImage image)
    {
        if (picture != Buttons || image.Width < 2 * ScrewButton.ClientWidth || image.Height < Top + ScrewButton.Height)
            return image;
        var rgb = image.Rgb.ToArray();
        foreach (var isLit in new[] { false, true })
        {
            var button = Draw(isLit);
            for (var y = 0; y < ScrewButton.Height; y++)
                for (var x = End; x < ScrewButton.ClientWidth - End; x++)
                {
                    var from = button.Pixels.AsSpan((y * ScrewButton.ClientWidth + x) * 4, 4);
                    if (from[3] == 0)
                        continue;
                    var to = rgb.AsSpan(((Top + y) * image.Width + (isLit ? ScrewButton.ClientWidth : 0) + x) * 3, 3);
                    from[..3].CopyTo(to);
                    // Black would be clear.
                    if (!to.ContainsAnyExcept((byte)0))
                        to.Fill(8);
                }
        }
        return new GfxImage(image.Width, image.Height, rgb);
    }

    private Bitmap Draw(bool isLit)
    {
        var button = new ScrewButton(default, ScrewButton.ClientWidth, Words);
        var canvas = new Canvas(new Size(ScrewButton.ClientWidth, ScrewButton.Height), name => name == "buttons/screw" ? new(new(1, 1), new byte[4]) : textures.Read(name), write);
        canvas.Draw(button.Draw(textures, isLit ? new(ScrewButton.ClientWidth / 2, ScrewButton.Height / 2) : null));
        return canvas.Bitmap;
    }
}
