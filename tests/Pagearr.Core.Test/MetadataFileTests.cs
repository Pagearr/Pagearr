using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.Configuration;
using Pagearr.Core.Datastore;
using Pagearr.Core.Http;
using Pagearr.Core.MediaCovers;
using Pagearr.Core.MediaFiles;

namespace Pagearr.Core.Test;

public class MetadataFileTests
{
    private static readonly Book Dune = new() { Id = 7, MediaType = MediaType.Audiobook, Title = "Dune & Sons", AuthorName = "Frank Herbert", Series = "Dune Chronicles #1", Year = 1965, Language = "eng", Isbn = "9780441013593", Description = "A <b>desert</b>\u0001 planet", Narrators = "Scott Brick, Orlagh Cassidy" };

    [Test]
    public void Opf_is_valid_and_has_series_and_author()
    {
        var text = MetadataFileService.Build(Dune);
        var values = XDocument.Parse(text).Descendants().Where(e => e.Name.LocalName == "meta").ToDictionary(e => e.Attribute("name")!.Value, e => e.Attribute("content")!.Value);
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.StartWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>"));
            Assert.That(text, Does.Contain("<dc:creator opf:role=\"aut\">Frank Herbert</dc:creator>"));
            Assert.That(text, Does.Contain("<dc:creator opf:role=\"nrt\">Scott Brick</dc:creator>").And.Contain("<dc:creator opf:role=\"nrt\">Orlagh Cassidy</dc:creator>"));
            Assert.That(text, Does.Contain("<dc:description>A &lt;b&gt;desert&lt;/b&gt; planet</dc:description>"));
            Assert.That(values["calibre:series"], Is.EqualTo("Dune Chronicles"));
            Assert.That(values["calibre:series_index"], Is.EqualTo("1"));
        });
    }

    [Test]
    public void Only_files_from_pagearr_are_replaced_or_deleted()
    {
        var folders = new AppFolders(Directory.CreateTempSubdirectory("pagearr-opf-").FullName);
        var database = DatabaseOptions.Sqlite(folders.MainDatabasePath);
        MigrationService.Migrate(database);
        var config = new ConfigRepository(new DbConnectionFactory(database));
        config.Save(new MediaManagementOptions(WriteMetadata: true));
        var services = new ServiceCollection();
        ExternalHttp.Register(services);
        using var provider = services.BuildServiceProvider();
        var covers = new MediaCoverService(folders, provider.GetRequiredService<ExternalHttp>(), NullLogger<MediaCoverService>.Instance);
        Directory.CreateDirectory(Path.Combine(folders.ConfigDir, "MediaCover", "Audiobook"));
        File.WriteAllText(Path.Combine(folders.ConfigDir, "MediaCover", "Audiobook", "7.jpg"), "picture");
        var service = new MetadataFileService(covers, config, NullLogger<MetadataFileService>.Instance);
        var book = Dune with { Path = Directory.CreateTempSubdirectory("pagearr-book-").FullName };
        var opf = Path.Combine(book.Path, "metadata.opf");
        var cover = Path.Combine(book.Path, "cover.jpg");

        service.Write(book);
        service.Write(book with { Title = "Dune Messiah" });
        Assert.That(File.ReadAllText(opf), Does.Contain("Dune Messiah"), "our own file follows the book");
        Assert.That(File.ReadAllText(cover), Is.EqualTo("picture"));

        var cached = Path.Combine(folders.ConfigDir, "MediaCover", "Audiobook", "7.jpg");
        var old = service.OwnCover(book);
        File.WriteAllText(cached, "new picture");
        service.Update(book with { Title = "Edited" }, old);
        Assert.That(File.ReadAllText(cover), Is.EqualTo("new picture"));
        Assert.That(File.ReadAllText(opf), Does.Contain("Edited"));
        File.WriteAllText(cover, "from somebody else");
        Assert.That(service.OwnCover(book), Is.Null);
        service.Update(book, service.OwnCover(book));
        Assert.That(File.ReadAllText(cover), Is.EqualTo("from somebody else"));
        File.Copy(cached, cover, overwrite: true);

        File.WriteAllText(Path.Combine(book.Path, "notes.txt"), "mine");
        service.DeleteIfAlone(book);
        Assert.That(File.Exists(opf), Is.True, "another file is still there");
        File.Delete(Path.Combine(book.Path, "notes.txt"));
        service.DeleteIfAlone(book);
        Assert.That(Directory.EnumerateFileSystemEntries(book.Path), Is.Empty);

        File.WriteAllText(opf, "from Calibre");
        File.WriteAllText(cover, "my own");
        service.Write(book);
        service.DeleteIfAlone(book);
        Assert.That((File.ReadAllText(opf), File.ReadAllText(cover)), Is.EqualTo(("from Calibre", "my own")));
    }

    [Test]
    public void Extras_of_a_single_file_need_the_same_name()
    {
        var folder = Directory.CreateTempSubdirectory("pagearr-extra-").FullName;
        foreach (var name in new[] { "Dune.m4b", "Dune.cue", "Other.cue", "Dune.txt" })
        {
            File.WriteAllText(Path.Combine(folder, name), name);
        }

        (string, string)[] imported = [(Path.Combine(folder, "Dune.m4b"), "/library/Frank Herbert - Dune.m4b")];
        Assert.Multiple(() =>
        {
            Assert.That(ImportService.Extras(Path.Combine(folder, "Dune.m4b"), imported, "cue", MediaType.Audiobook).Select(e => e.Name), Is.EqualTo(new[] { "Frank Herbert - Dune.cue" }));
            Assert.That(ImportService.Extras(folder, imported, "cue", MediaType.Audiobook).Select(e => e.Name), Is.EquivalentTo(new[] { "Frank Herbert - Dune.cue", "Other.cue" }));
            Assert.That(ImportService.Extras(folder, imported, "txt", MediaType.Book), Is.Empty, "txt is a book format");
            Assert.That(ImportService.Extras(folder, imported, "", MediaType.Audiobook), Is.Empty);
        });
    }
}
