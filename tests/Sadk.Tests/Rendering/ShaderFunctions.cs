using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sadk.Tests.Rendering;

/// <summary>
/// Runs the plain functions of a shader include as they stand in its file: their text is written as C# (three-component vectors,
/// structures, <c>out</c> parameters, the built-in functions they use) and compiled in memory, so a test checks the shader's own
/// arithmetic and not a copy of it. Uniforms are fields a test sets; functions that sample textures or read a processor's built-ins
/// are not supported (their include is not a candidate).
/// </summary>
sealed class ShaderFunctions
{
    readonly Type type;

    /// <summary>
    /// A colour or a direction in the shader's functions, in double precision.
    /// </summary>
    public readonly record struct Vec3(double R, double G, double B)
    {
        public Vec3(double v) : this(v, v, v) { }
        public double this[int i] => i switch { 0 => R, 1 => G, _ => B };
    }

    // the GLSL the functions are written in: vec3 with its operators, the built-in functions
    const string Prelude = """
        using System;
        public struct vec3
        {
            public double r, g, b;
            public vec3(double r, double g, double b) { this.r = r; this.g = g; this.b = b; }
            public double x { get => r; set => r = value; }
            public double y { get => g; set => g = value; }
            public double z { get => b; set => b = value; }
            public static vec3 operator +(vec3 a, vec3 c) => new vec3(a.r + c.r, a.g + c.g, a.b + c.b);
            public static vec3 operator -(vec3 a, vec3 c) => new vec3(a.r - c.r, a.g - c.g, a.b - c.b);
            public static vec3 operator -(vec3 a) => new vec3(-a.r, -a.g, -a.b);
            public static vec3 operator *(vec3 a, vec3 c) => new vec3(a.r * c.r, a.g * c.g, a.b * c.b);
            public static vec3 operator /(vec3 a, vec3 c) => new vec3(a.r / c.r, a.g / c.g, a.b / c.b);
            public static vec3 operator *(vec3 a, double s) => new vec3(a.r * s, a.g * s, a.b * s);
            public static vec3 operator *(double s, vec3 a) => a * s;
            public static vec3 operator /(vec3 a, double s) => new vec3(a.r / s, a.g / s, a.b / s);
        }
        public struct bvec3 { public bool r, g, b; }
        public struct vec4 { public vec3 rgb; public double a; }
        public struct mat4
        {
            readonly vec4[] columns;
            public mat4(double[] rgb) { columns = new vec4[4]; for (int i = 0; i < 4; i++) columns[i].rgb = new vec3(rgb[3 * i], rgb[3 * i + 1], rgb[3 * i + 2]); }
            public vec4 this[int i] => columns[i];
        }
        public static class Shader
        {
            static vec3 Each(vec3 a, Func<double, double> f) => new vec3(f(a.r), f(a.g), f(a.b));
            static vec3 Each(vec3 a, vec3 c, Func<double, double, double> f) => new vec3(f(a.r, c.r), f(a.g, c.g), f(a.b, c.b));
            static vec3 vec3(double v) => new vec3(v, v, v);
            static vec3 vec3(double r, double g, double b) => new vec3(r, g, b);
            static double dot(vec3 a, vec3 c) => a.r * c.r + a.g * c.g + a.b * c.b;
            static double pow(double a, double e) => Math.Pow(a, e);
            static vec3 pow(vec3 a, vec3 e) => Each(a, e, Math.Pow);
            static double max(double a, double c) => Math.Max(a, c);
            static double min(double a, double c) => Math.Min(a, c);
            static vec3 max(vec3 a, vec3 c) => Each(a, c, Math.Max);
            static vec3 min(vec3 a, vec3 c) => Each(a, c, Math.Min);
            static double floor(double v) => Math.Floor(v);
            static double mod(double a, double c) => a - c * Math.Floor(a / c);
            static double clamp(double v, double lo, double hi) => Math.Min(Math.Max(v, lo), hi);
            static vec3 mix(vec3 a, vec3 c, double t) => a * (1.0 - t) + c * t;
            static vec3 mix(vec3 a, vec3 c, bvec3 t) => new vec3(t.r ? c.r : a.r, t.g ? c.g : a.g, t.b ? c.b : a.b);
            static bvec3 lessThan(vec3 a, vec3 c) => new bvec3 { r = a.r < c.r, g = a.g < c.g, b = a.b < c.b };
        """;

    /// <param name="include">the include (a logical path), read alone: what it includes is left out, <paramref name="with"/> stands for it</param>
    /// <param name="with">further GLSL text its functions need (functions of its includes, uniforms as <c>vec3 name;</c>)</param>
    /// <param name="defines">the names defined for its <c>#ifdef</c>s</param>
    public ShaderFunctions(string include, string with, params string[] defines)
    {
        var text = with + "\n" + ShaderSources.Text(include);
        text = Regex.Replace(text, "//[^\n]*", "");
        text = Regex.Replace(text, @"^\s*#(include|define|ifndef SADK_|error)[^\n]*$", m => m.Value.Contains("#ifndef") ? "#if true" : "", RegexOptions.Multiline);
        text = Regex.Replace(text, @"#ifdef\s+(\w+)", "#if $1");
        text = Regex.Replace(text, @"\bfloat\b", "double");
        // a structure's members, and what a test sets, are open; so are the functions
        text = Regex.Replace(text, @"struct\s+(\w+)\s*\{([^}]*)\}\s*;", m => "public struct " + m.Groups[1].Value + " {"
            + Regex.Replace(m.Groups[2].Value, @"(?=\b(vec3|double)\s+\w+;)", "public ") + "}");
        text = Regex.Replace(text, @"^(?=(vec3|double)\s+\w+\s*;)", "public static ", RegexOptions.Multiline);
        text = Regex.Replace(text, @"^(?=(vec3|double|\w+)\s+\w+\([^;]*\)\s*\{)", "public static ", RegexOptions.Multiline);
        // an argument for an out parameter names it in C#: the parameters' own names are used for them everywhere
        foreach (var name in Regex.Matches(text, @"\bout\s+\w+\s+(\w+)").Select(m => m.Groups[1].Value).Distinct().ToList())
            text = Regex.Replace(text, $@"(?<=\w\([^;{{]*,\s*)(?<!out\s+\w+\s+){name}(?=\s*[,)])", "out " + name);
        var source = string.Concat(defines.Select(d => $"#define {d}\n")) + Prelude + text + "\n}\n";
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal)).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Shader" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + source);
        type = Assembly.Load(image.ToArray()).GetType("Shader")!;
    }

    /// <summary>
    /// Sets a uniform.
    /// </summary>
    public void Set(string uniform, object value) => type.GetField(uniform)!.SetValue(null, To(value, type.GetField(uniform)!.FieldType));

    /// <summary>
    /// Calls a function: its value, then its <c>out</c> parameters in their order. The arguments are its other parameters (a
    /// <see cref="Vec3"/>, a number, four <see cref="Vec3"/> as a <c>mat4</c>'s columns, a structure another call gave).
    /// </summary>
    public object[] Call(string function, params object[] args)
    {
        var method = type.GetMethod(function)!;
        var parameters = method.GetParameters();
        var all = new object?[parameters.Length];
        int next = 0;
        for (int i = 0; i < all.Length; i++)
            if (!parameters[i].IsOut) all[i] = To(args[next++], parameters[i].ParameterType);
        var value = method.Invoke(null, all)!;
        return new[] { From(value) }.Concat(all.Where((_, i) => parameters[i].IsOut).Select(v => From(v!))).ToArray();
    }

    /// <summary>
    /// A member of a structure a call gave.
    /// </summary>
    public static Vec3 Member(object structure, string name) => (Vec3)From(structure.GetType().GetField(name)!.GetValue(structure)!);

    static object To(object value, Type type) => value switch
    {
        Vec3 v => Activator.CreateInstance(type, v.R, v.G, v.B)!,
        Vec3[] columns => Activator.CreateInstance(type, columns.SelectMany(c => new[] { c.R, c.G, c.B }).ToArray())!,
        double or float or int => System.Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture),
        _ => value,
    };

    static object From(object value)
    {
        if (value.GetType().Name != "vec3") return value;
        double Of(string f) => (double)value.GetType().GetField(f)!.GetValue(value)!;
        return new Vec3(Of("r"), Of("g"), Of("b"));
    }
}
