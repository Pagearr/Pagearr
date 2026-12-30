using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Extensions.Logging;
using Pagearr.Core.Books;
using Pagearr.Core.Configuration;
using Pagearr.Core.MediaCovers;

namespace Pagearr.Core.MediaFiles;

/// <summary>
/// Writes metadata.opf and the cover next to a book's files, for Audiobookshelf, Calibre and other readers
/// (Sonarr: Settings > Metadata). Files Pagearr did not write are never replaced or deleted.
/// </summary>
public sealed partial class MetadataFileService(MediaCoverService covers, ConfigRepository config, ILogger<MetadataFileService> logger)
{
    private const string FileName = "metadata.opf";
    private const string Generator = "Pagearr";
    private const string Opf = "http://www.idpf.org/2007/opf";
    private const string Dc = "http://purl.org/dc/elements/1.1/";

    public void Write(Book book)
    {
        var options = config.MediaManagementOptions();
        if (!options.WriteMetadata || !Directory.Exists(book.Path))
        {
            return;
        }

        try
        {
            var path = Path.Combine(book.Path, FileName);
            var content = Build(book);
            var exists = File.Exists(path);
            if (!exists || (IsOurs(path) && File.ReadAllText(path) != content))
            {
                // Next to the target and then renamed, so a full disk never leaves half a file.
                var temp = path + ".partial";
                File.WriteAllText(temp, content);
                File.Move(temp, path, overwrite: true);
                FilePermissions.Apply([path], options.ChmodFolder, logger);
            }

            if (covers.Find(book.MediaType, book.Id) is { } cover && CoverIn(book.Path) is null)
            {
                var target = Path.Combine(book.Path, "cover" + Path.GetExtension(cover));
                File.Copy(cover, target);
                FilePermissions.Apply([target], options.ChmodFolder, logger);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogWarning("Could not write metadata for {Book}: {Error}", book.Title, e.Message);
        }
    }

    /// <summary>The cover next to the files, when it is the one Pagearr has and not somebody else's.</summary>
    public string? OwnCover(Book book)
    {
        try
        {
            return Directory.Exists(book.Path) && CoverIn(book.Path) is { } cover && covers.Find(book.MediaType, book.Id) is { } cached
                && File.ReadAllBytes(cover).AsSpan().SequenceEqual(File.ReadAllBytes(cached)) ? cover : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the files again after the book was edited, only where Pagearr wrote them before.</summary>
    /// <param name="oldCover"><see cref="OwnCover"/> from before the edit.</param>
    public void Update(Book book, string? oldCover)
    {
        try
        {
            if (!config.MediaManagementOptions().WriteMetadata || Path.Combine(book.Path, FileName) is var opf && !(File.Exists(opf) && IsOurs(opf)))
            {
                return;
            }

            if (oldCover is not null)
            {
                File.Delete(oldCover);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not write metadata for {Book}: {Error}", book.Title, e.Message);
            return;
        }

        Write(book);
    }

    /// <summary>Removes Pagearr's own files when nothing else is left in the folder, so it can be deleted.</summary>
    public void DeleteIfAlone(Book book)
    {
        try
        {
            if (!Directory.Exists(book.Path))
            {
                return;
            }

            List<string> ours = [];
            if (Path.Combine(book.Path, FileName) is var opf && File.Exists(opf) && IsOurs(opf))
            {
                ours.Add(opf);
            }

            if (OwnCover(book) is { } cover)
            {
                ours.Add(cover);
            }

            if (Directory.EnumerateFileSystemEntries(book.Path).All(ours.Contains))
            {
                ours.ForEach(File.Delete);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not clean up {Path}: {Error}", book.Path, e.Message);
        }
    }

    public static string Build(Book book)
    {
        var series = SeriesNumber().Match(book.Series ?? string.Empty);
        using var text = new Utf8Writer();
        using (var xml = XmlWriter.Create(text, new XmlWriterSettings { Indent = true, NewLineChars = "\n" }))
        {
            // Same prefixes as Calibre writes: some readers look for "dc:title" and "meta" as plain names.
            xml.WriteStartElement(string.Empty, "package", Opf);
            xml.WriteAttributeString("version", "2.0");
            xml.WriteStartElement("metadata", Opf);
            xml.WriteAttributeString("xmlns", "dc", null, Dc);
            xml.WriteAttributeString("xmlns", "opf", null, Opf);
            Element("title", book.Title);
            Element("creator", book.AuthorName, "role", "aut");
            foreach (var narrator in (book.Narrators ?? string.Empty).Split(',', StringSplitOptions.TrimEntries))
            {
                Element("creator", narrator, "role", "nrt");
            }

            Element("date", book.ReleaseDate ?? book.Year?.ToString("0000", CultureInfo.InvariantCulture));
            Element("language", book.Language);
            Element("description", book.Description);
            Element("identifier", book.Isbn, "scheme", "ISBN");
            Meta("calibre:series", series.Success ? series.Groups["name"].Value : book.Series);
            Meta("calibre:series_index", series.Success ? series.Groups["number"].Value : null);
            Meta("generator", Generator);
            xml.WriteEndElement();
            xml.WriteEndElement();

            void Element(string name, string? value, string? attribute = null, string? attributeValue = null)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    xml.WriteStartElement("dc", name, Dc);
                    if (attribute is not null)
                    {
                        xml.WriteAttributeString("opf", attribute, Opf, attributeValue);
                    }

                    xml.WriteString(Clean(value));
                    xml.WriteEndElement();
                }
            }

            void Meta(string name, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    xml.WriteStartElement(string.Empty, "meta", Opf);
                    xml.WriteAttributeString("name", name);
                    xml.WriteAttributeString("content", Clean(value));
                    xml.WriteEndElement();
                }
            }
        }

        return text.ToString();
    }

    private static string Clean(string value) => new([.. value.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c))]);

    private static bool IsOurs(string path) =>
        new FileInfo(path) is { LinkTarget: null, Length: < 1024 * 1024 } && File.ReadAllText(path).Contains($"name=\"generator\" content=\"{Generator}\"", StringComparison.Ordinal);

    private static string? CoverIn(string folder) =>
        Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals("cover", StringComparison.OrdinalIgnoreCase)
            && MediaCoverService.ContentTypes.ContainsKey(Path.GetExtension(f).ToLowerInvariant()));

    [GeneratedRegex(@"^(?<name>.+?)[\s,;:(]+(#|book |vol\.? |volume )\s*(?<number>\d+(\.\d+)?)\)?$", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesNumber();

    private sealed class Utf8Writer() : StringWriter(CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}
