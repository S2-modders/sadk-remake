using System.Xml;
using System.Xml.Linq;
using Sadk.Engine.Assets;

namespace Sadk.Engine.Mods;

/// <summary>
/// Where something in a presentation document (<see cref="PresentationDocuments"/>) was written: a merged document holds what
/// several mods wrote, in files and in patches, so a report about one entry names the file its author has to look at.
/// </summary>
/// <param name="Owner">the mod, or the layer the file lies in (<c>install</c>)</param>
/// <param name="File">the document or patch file, by its path below the mod's folder of assets or patches</param>
/// <param name="Line">the line in it</param>
public sealed record DocumentSource(string Owner, string File, int Line)
{
    /// <summary>
    /// The source of an element or an attribute of a document <see cref="PresentationDocuments"/> built; null for any other.
    /// </summary>
    public static DocumentSource? Of(XObject? at)
    {
        for (var o = at; o is not null; o = o.Parent)
            if (o.Annotation<DocumentSource>() is { } s)
                // the root of a file as it was read says which file it is, and everything in it has its own line
                return s.Line == 0 && at is IXmlLineInfo line && line.HasLineInfo() ? s with { Line = line.LineNumber } : s;
        return null;
    }

    /// <summary>
    /// A report about an entry of a document as one line for the log, in the form of a <see cref="Diagnostic"/>:
    /// <c>[mod] file:line: what</c>. An entry a patch wrote names the patch file and the document beside it; one whose source is not
    /// known names the document alone.
    /// </summary>
    /// <param name="document">the document's logical path</param>
    /// <param name="at">the element or attribute the report is about</param>
    /// <param name="what">what is wrong</param>
    public static string Describe(string document, XObject? at, string what) => Of(at) is not { } s ? $"{document}: {what}"
        : new Diagnostic(s.Owner, DiagnosticSeverity.Warning, $"{s.File}:{s.Line}",
            LogicalPath.Key(s.File) == LogicalPath.Key(document) ? what : $"{document}: {what}").ToString();

    /// <summary>
    /// A document read from a file, which <see cref="Of"/> answers for every element and attribute of it.
    /// </summary>
    internal static XDocument Load(Stream from, string owner, string file)
    {
        var doc = XDocument.Load(from, LoadOptions.SetLineInfo);
        doc.Root?.AddAnnotation(new DocumentSource(owner, file, 0));
        return doc;
    }

    /// <summary>
    /// A copy of an element that keeps its sources: a copy has neither the lines nor the parents they are found by.
    /// </summary>
    internal static XElement Copy(XElement e)
    {
        var copy = new XElement(e);
        foreach (var (from, to) in e.DescendantsAndSelf().Zip(copy.DescendantsAndSelf()))
            if (Of(from) is { } s) to.AddAnnotation(s);
        return copy;
    }
}
