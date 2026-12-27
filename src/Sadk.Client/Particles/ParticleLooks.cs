using System.Globalization;
using System.Xml.Linq;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// core.game's <c>visuals/particles.xml</c> (docs/remake/renderer.md §16), a presentation document a mod replaces or
/// patches: the effect folder, the atlas and the sphere normal map, the process shader and the shader of each pass of
/// <c>particle_shader.fx</c>, and the share and bound per detail level. What is missing is reported and left out.
/// </summary>
public sealed class ParticleLooks
{
    readonly Dictionary<int, string> passShaders = new(), displayShaders = new();
    readonly Dictionary<ParticleDetail, (float Share, int Particles)> budgets = new();

    /// <summary>
    /// The folder of the effect files (logical path).
    /// </summary>
    public string EffectFolder { get; private set; } = "";

    /// <summary>
    /// The atlas every effect draws from, as an original reference.
    /// </summary>
    public string Atlas { get; private set; } = "";

    /// <summary>
    /// The hemisphere normal map of passes 1 and 2, as an original reference; empty for none.
    /// </summary>
    public string SphereNormal { get; private set; } = "";

    /// <summary>
    /// The particles' process shader.
    /// </summary>
    public string ProcessShader { get; private set; } = "";

    /// <summary>
    /// What could not be read.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The passes the document names, in order.
    /// </summary>
    public IEnumerable<int> Passes => passShaders.Keys.Order();

    /// <summary>
    /// The shader of a pass, or null when the document names none.
    /// </summary>
    public string? PassShader(int pass) => passShaders.GetValueOrDefault(pass);

    /// <summary>
    /// The shader of a pass in the display pass (<see cref="DisplayPass"/>), or null when the document names none: its particles
    /// are then drawn in the 3D scene.
    /// </summary>
    public string? DisplayShader(int pass) => displayShaders.GetValueOrDefault(pass);

    /// <summary>
    /// Why the particles of a pass are drawn in the 3D scene though the renderer has a display pass: the document names no
    /// shader for it there, or a mod changed the 3D scene's shaders alone (<see cref="DisplayShaders"/>), by the document or by
    /// a file. Null when the display pass draws them, empty for a pass the document does not name.
    /// </summary>
    /// <param name="pass">the pass</param>
    /// <param name="shipped">the document as core.game has it (<see cref="DisplayShaders.Shipped"/>)</param>
    /// <param name="vfs">the files, the mods' over the shipped ones</param>
    public string? WhyInScene(int pass, ParticleLooks shipped, Sadk.Engine.Assets.VirtualFileSystem vfs)
    {
        if (PassShader(pass) is not { } scene) return "";                       // an effect of it is reported when it starts
        if (DisplayShader(pass) is not { } display) return $"{scene} has no display shader";
        if (display == shipped.DisplayShader(pass) && (scene != shipped.PassShader(pass) || ProcessShader != shipped.ProcessShader))
            return $"visuals/particles.xml names {(scene != shipped.PassShader(pass) ? scene : ProcessShader)}, and no display shader beside it";
        return DisplayShaders.Overruled(vfs, display, scene, ProcessShader);
    }

    /// <summary>
    /// The share of each pool drawn at a detail level and the particles shown in view at most (<see cref="EmitterBudget"/>;
    /// <see cref="int.MaxValue"/> without a bound); nothing (share 0) for a level the document does not name.
    /// </summary>
    public (float Share, int Particles) Budget(ParticleDetail detail) =>
        budgets.TryGetValue(detail, out var b) ? b : (0, 0);

    public static ParticleLooks Parse(XDocument? doc)
    {
        var l = new ParticleLooks();
        var root = doc?.Root;
        if (root is null || root.Name.LocalName != "ParticleLooks")
        {
            l.Problems.Add("visuals/particles.xml: no <ParticleLooks>: no particle effect is drawn");
            return l;
        }
        l.EffectFolder = Attr(root.Element("Effects"), "folder");
        var tex = root.Element("Textures");
        l.Atlas = Attr(tex, "atlas");
        l.SphereNormal = (string?)tex?.Attribute("sphereNormal") ?? "";
        var shaders = root.Element("Shaders");
        l.ProcessShader = Attr(shaders, "process");
        foreach (var p in shaders?.Elements("Pass") ?? Enumerable.Empty<XElement>())
        {
            if (int.TryParse((string?)p.Attribute("index"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)
                && ((string?)p.Attribute("shader"))?.Trim() is { Length: > 0 } s)
            {
                l.passShaders[i] = s;
                if (((string?)p.Attribute("display"))?.Trim() is { Length: > 0 } d) l.displayShaders[i] = d;
            }
            else l.Problems.Add($"visuals/particles.xml: a <Pass> without index or shader");
        }
        foreach (var b in root.Elements("Budget"))
        {
            if (!Enum.TryParse<ParticleDetail>((string?)b.Attribute("detail"), true, out var detail))
            {
                l.Problems.Add($"visuals/particles.xml: <Budget detail=\"{(string?)b.Attribute("detail")}\"> is no detail level");
                continue;
            }
            l.budgets[detail] = (Num(b, "share", 1), Num(b, "particles", -1) is >= 0 and var n ? (int)n : int.MaxValue);
        }
        return l;

        string Attr(XElement? e, string name)
        {
            var v = ((string?)e?.Attribute(name))?.Trim();
            if (string.IsNullOrEmpty(v)) l.Problems.Add($"visuals/particles.xml: <{e?.Name.LocalName ?? "?"} {name}> missing");
            return v ?? "";
        }

        float Num(XElement e, string name, float fallback)
        {
            if (e.Attribute(name)?.Value is not { } v) return fallback;
            if (float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f;
            l.Problems.Add($"visuals/particles.xml: <Budget {name}=\"{v}\"> is no number");
            return fallback;
        }
    }
}
