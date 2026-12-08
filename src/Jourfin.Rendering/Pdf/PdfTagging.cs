using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Jourfin.Rendering.Pdf;

/// <summary>
/// The structure tree Skia does not write (ADR-006): after the pages are drawn, each page's content stream is read
/// again. An image drawn inside a photo's frame becomes a figure with the photo's description, a text block inside a
/// text's frame a paragraph, and text inside a map (its labels) an artifact; the figures and paragraphs go into a
/// structure tree in drawing order, which is the page's reading order. Placement is matched by geometry: the
/// renderer reports where it put each element, this follows the content's transforms.
/// </summary>
internal static partial class PdfTagging
{
    /// <summary>
    /// Marks the pages' content and adds the structure tree's objects; returns the catalog entries to add, or an empty
    /// string when there was nothing to tag.
    /// </summary>
    /// <param name="objects">The file's objects by number, changed in place.</param>
    /// <param name="pages">The page objects in order.</param>
    /// <param name="tags">What each page's drawing placed where.</param>
    /// <param name="root">The catalog's object number.</param>
    public static string Tag(SortedDictionary<int, string> objects, IReadOnlyList<int> pages, IReadOnlyList<IReadOnlyList<PdfTag>> tags)
    {
        if (tags.All(t => t.Count == 0)) return "";
        var next = objects.Keys.Max() + 1;
        var treeRoot = next++;
        var document = next++;
        var parentTree = next++;
        var children = new List<int>();
        var nextKey = pages.Select(n => StructParents().Match(objects[n][..Dictionary(objects[n])])).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();
        var parents = new StringBuilder();
        for (var p = 0; p < pages.Count && p < tags.Count; p++)
        {
            if (tags[p].Count == 0) continue;
            var page = objects[pages[p]];
            if (ContentsReference().Match(page[..Dictionary(page)]) is not { Success: true } contents) continue;
            var stream = int.Parse(contents.Groups[1].Value, CultureInfo.InvariantCulture);
            // The reported boxes are in the drawing canvas's device space, which the stream's first transform maps to the page.
            var boxes = tags[p].Select(t => (Box: SKRect.Inflate(t.Box, 2, 2), t.Role, t.Alt)).ToList();
            if (Rewrite(objects[stream], boxes) is not var (body, marks) || marks.Count == 0) continue;
            objects[stream] = body;

            // One structure element per tagged element, in the order its content first appears.
            var mcidOwner = new List<int>();
            var owners = new Dictionary<int, int>();
            foreach (var (mcid, tag) in marks)
            {
                if (!owners.TryGetValue(tag, out var number))
                {
                    number = next++;
                    owners[tag] = number;
                    children.Add(number);
                }
                mcidOwner.Add(number);
            }
            foreach (var (tag, number) in owners)
            {
                var (_, role, alt) = boxes[tag];
                var kids = string.Join(" ", marks.Where(m => m.Tag == tag).Select(m => m.Mcid.ToString(CultureInfo.InvariantCulture)));
                var altEntry = role == "Figure" && alt is { Length: > 0 } ? $"/Alt {Utf16(alt)}\n" : "";
                objects[number] = $"{number} 0 obj\n<</Type /StructElem\n/S /{role}\n/P {document} 0 R\n/Pg {pages[p]} 0 R\n{altEntry}/K [{kids}]>>\nendobj\n";
            }
            // Skia already gives each page a key into the parent tree; a page without one gets the next free key.
            int key;
            if (StructParents().Match(page[..Dictionary(page)]) is { Success: true } existing)
            {
                key = int.Parse(existing.Groups[1].Value, CultureInfo.InvariantCulture);
                objects[pages[p]] = page.Insert(existing.Index + existing.Length, "\n/Tabs /S");
            }
            else
            {
                key = nextKey;
                var at = ObjectStart().Match(page);
                objects[pages[p]] = page.Insert(at.Index + at.Length, $"\n/StructParents {key}\n/Tabs /S\n");
            }
            nextKey = Math.Max(nextKey, key + 1);
            parents.Append(CultureInfo.InvariantCulture, $"{key} [{string.Join(" ", mcidOwner.Select(n => $"{n} 0 R"))}]\n");
        }
        if (children.Count == 0) return "";
        objects[treeRoot] = $"{treeRoot} 0 obj\n<</Type /StructTreeRoot\n/K [{document} 0 R]\n/ParentTree {parentTree} 0 R\n/ParentTreeNextKey {nextKey}>>\nendobj\n";
        objects[document] = $"{document} 0 obj\n<</Type /StructElem\n/S /Document\n/P {treeRoot} 0 R\n/K [{string.Join(" ", children.Select(c => $"{c} 0 R"))}]>>\nendobj\n";
        objects[parentTree] = $"{parentTree} 0 obj\n<</Nums [\n{parents}]>>\nendobj\n";
        return $"/MarkInfo << /Marked true >>\n/StructTreeRoot {treeRoot} 0 R\n";
    }

    /// <summary>
    /// Rewrites one content stream with marked content around images and text blocks inside the boxes. Returns the
    /// new object and, in order, each marked-content id with the box it belongs to; null when the stream cannot be read.
    /// </summary>
    private static (string Body, List<(int Mcid, int Tag)> Marks)? Rewrite(string body, IReadOnlyList<(SKRect Box, string Role, string? Alt)> boxes)
    {
        var dictionaryEnd = Dictionary(body);
        var head = body[..dictionaryEnd];
        var start = body.IndexOf('\n', dictionaryEnd) + 1;
        var end = body.LastIndexOf("endstream", StringComparison.Ordinal);
        if (start <= 0 || end < start) return null;
        while (end > start && body[end - 1] is '\n' or '\r') end--;
        var raw = Encoding.Latin1.GetBytes(body[start..end]);
        var flate = head.Contains("/FlateDecode", StringComparison.Ordinal);
        byte[] plain;
        try
        {
            plain = flate ? Inflate(raw) : raw;
        }
        catch (InvalidDataException)
        {
            return null;
        }

        var tokens = Tokens(Encoding.Latin1.GetString(plain));
        var output = new StringBuilder();
        var marks = new List<(int, int)>();
        var stack = new Stack<SKMatrix>();
        var ctm = SKMatrix.Identity;
        SKMatrix? device = null;
        var drawn = false;
        var operands = new List<string>();
        SKPoint Device(SKPoint at) => device is { } d ? d.MapPoint(at) : at;
        int? Owner(SKPoint at, bool image)
        {
            // The last element drawn there wins: it is on top.
            for (var i = boxes.Count - 1; i >= 0; i--)
            {
                var (box, role, _) = boxes[i];
                if (!box.Contains(at)) continue;
                if (image ? role is "Figure" or "Artifact" : role is "P" or "Artifact") return i;
            }
            return null;
        }
        void Emit(IEnumerable<string> words)
        {
            foreach (var w in words) output.Append(w).Append(w == "\n" ? "" : " ");
        }
        void Marked(int tag, IEnumerable<string> content)
        {
            var role = boxes[tag].Role;
            if (role == "Artifact")
            {
                output.Append("/Artifact BMC\n");
                Emit(content);
                output.Append("\nEMC\n");
                return;
            }
            var mcid = marks.Count;
            marks.Add((mcid, tag));
            output.Append(CultureInfo.InvariantCulture, $"/{role} <</MCID {mcid}>> BDC\n");
            Emit(content);
            output.Append("\nEMC\n");
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (!IsOperator(t))
            {
                operands.Add(t);
                continue;
            }
            switch (t)
            {
                case "q":
                    stack.Push(ctm);
                    break;
                case "Q":
                    ctm = stack.Count > 0 ? stack.Pop() : SKMatrix.Identity;
                    break;
                case "cm" when operands.Count >= 6:
                    var m = Numbers(operands, 6);
                    var step = new SKMatrix(m[0], m[2], m[4], m[1], m[3], m[5], 0, 0, 1);
                    // Skia's first transform, before anything is drawn, takes its device space to the page.
                    if (!drawn && stack.Count == 0 && device is null && step.TryInvert(out var back)) device = back;
                    ctm = SKMatrix.Concat(ctm, step);
                    break;
                case "Do":
                    drawn = true;
                    var centre = Device(ctm.MapPoint(0.5f, 0.5f));
                    if (Owner(centre, image: true) is { } owner)
                    {
                        Marked(owner, [.. operands, t]);
                        operands.Clear();
                        continue;
                    }
                    break;
                case "BT":
                    drawn = true;
                    // The whole text block, to find where it starts before marking it.
                    var block = new List<string>(operands) { t };
                    operands.Clear();
                    var text = SKMatrix.Identity;
                    SKPoint? origin = null;
                    var args = new List<string>();
                    for (i++; i < tokens.Count; i++)
                    {
                        var u = tokens[i];
                        block.Add(u);
                        if (!IsOperator(u))
                        {
                            args.Add(u);
                            continue;
                        }
                        if (u == "Tm" && args.Count >= 6)
                        {
                            var a = Numbers(args, 6);
                            text = new SKMatrix(a[0], a[2], a[4], a[1], a[3], a[5], 0, 0, 1);
                        }
                        else if (u is "Td" or "TD" && args.Count >= 2)
                        {
                            var a = Numbers(args, 2);
                            text = SKMatrix.Concat(text, SKMatrix.CreateTranslation(a[0], a[1]));
                        }
                        else if (u is "Tj" or "TJ" or "'" or "\"") origin ??= SKMatrix.Concat(ctm, text).MapPoint(0, 0);
                        args.Clear();
                        if (u == "ET") break;
                    }
                    if (origin is { } o && Owner(Device(o), image: false) is { } writer) Marked(writer, block);
                    else
                    {
                        Emit(block);
                        output.Append('\n');
                    }
                    continue;
            }
            Emit([.. operands, t]);
            output.Append('\n');
            operands.Clear();
        }
        Emit(operands);

        var bytes = Encoding.Latin1.GetBytes(output.ToString());
        var stored = flate ? Deflate(bytes) : bytes;
        var newHead = LengthEntry().Replace(head, $"/Length {stored.Length}", 1);
        return ($"{newHead}stream\n{Encoding.Latin1.GetString(stored)}\nendstream\nendobj\n", marks);
    }

    private static float[] Numbers(List<string> operands, int count) =>
        [.. operands.Skip(operands.Count - count).Select(x => float.Parse(x, NumberStyles.Float, CultureInfo.InvariantCulture))];

    /// <summary>A content stream's words: numbers, names, strings, arrays and dictionaries' brackets, operators.</summary>
    private static List<string> Tokens(string s)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (c == '%')
            {
                while (i < s.Length && s[i] is not ('\n' or '\r')) i++;
                continue;
            }
            var from = i;
            if (c == '(')
            {
                var depth = 0;
                for (; i < s.Length; i++)
                {
                    if (s[i] == '\\') { i++; continue; }
                    if (s[i] == '(') depth++;
                    else if (s[i] == ')' && --depth == 0) { i++; break; }
                }
            }
            else if (c == '<' && i + 1 < s.Length && s[i + 1] == '<') i += 2;
            else if (c == '>' && i + 1 < s.Length && s[i + 1] == '>') i += 2;
            else if (c == '<')
            {
                i = s.IndexOf('>', i) + 1;
                if (i == 0) i = s.Length;
            }
            else if (c is '[' or ']' or '{' or '}') i++;
            else
            {
                i++;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%')) i++;
            }
            tokens.Add(s[from..i]);
        }
        return tokens;
    }

    private static bool IsOperator(string t) =>
        t.Length > 0 && (char.IsLetter(t[0]) || t is "'" or "\"") && t is not ("true" or "false" or "null");

    private static byte[] Inflate(byte[] data)
    {
        using var input = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return output.ToArray();
    }

    /// <summary>A text string in UTF-16 with its byte order mark, as PDF wants for anything beyond Latin.</summary>
    private static string Utf16(string s) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)) + ">";

    private static int Dictionary(string body) => body.IndexOf("stream", StringComparison.Ordinal) is var s and >= 0 ? s : body.Length;

    [GeneratedRegex(@"(\d+) 0 obj\s*<<")]
    private static partial Regex ObjectStart();

    [GeneratedRegex(@"/StructParents (\d+)")]
    private static partial Regex StructParents();

    [GeneratedRegex(@"/Contents (\d+) 0 R")]
    private static partial Regex ContentsReference();

    [GeneratedRegex(@"/Length \d+")]
    private static partial Regex LengthEntry();
}
