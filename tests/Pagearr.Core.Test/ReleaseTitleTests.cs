using Pagearr.Common;
using Pagearr.Core.Books;
using Pagearr.Core.MediaFiles;

namespace Pagearr.Core.Test;

public class ReleaseTitleTests
{
    [TestCase("Frank Herbert - Dune (1965) [EPUB]", "Dune", "Frank Herbert")]
    [TestCase("Herbert, Frank - Dune [1965] retail epub", "Dune", "Frank Herbert")]
    [TestCase("Frank.Herbert.Dune.1965.Retail.EPUB.eBook-GRP", "Dune", "Frank Herbert")]
    [TestCase("Dune by Frank Herbert Unabridged Audiobook 64kbps", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Dune 01 - Dune", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Dune - Dune Chronicles 1 epub", "Dune", "Frank Herbert")]
    [TestCase("Dune - Frank Herbert (CD 1-10) mp3", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Dune 02 - Dune Messiah", "Dune Messiah", "Frank Herbert")]
    [TestCase("JRR Tolkien - The Hobbit epub", "The Hobbit", "J. R. R. Tolkien")]
    [TestCase("The Hobbit - J.R.R. Tolkien.epub", "The Hobbit", "J. R. R. Tolkien")]
    [TestCase("Stephen King - It epub", "It", "Stephen King")]
    [TestCase("George Orwell - 1984 (1949) epub", "1984", "George Orwell")]
    [TestCase("Joseph.Heller.Catch-22.epub", "Catch-22", "Joseph Heller")]
    [TestCase("Orson Scott Card - Enders Game epub", "Ender's Game", "Orson Scott Card")]
    [TestCase("Anne Lamott - Bird by Bird epub", "Bird by Bird", "Anne Lamott")]
    [TestCase("Yuval Noah Harari - Sapiens A Brief History of Humankind epub", "Sapiens: A Brief History of Humankind", "Yuval Noah Harari")]
    [TestCase("Jo Nesbo - Snomannen epub", "Snømannen", "Jo Nesbø")]
    [TestCase("Jo Nesboe - Snoemannen epub", "Snømannen", "Jo Nesbø")]
    [TestCase("Maja Lunde - Blaa epub", "Blå", "Maja Lunde")]
    public void Matches_the_book(string release, string title, string author) =>
        Assert.That(ReleaseTitle.Matches(release, title, author), Is.True);

    [TestCase("Frank Herbert - Dune Messiah (epub)", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Children of Dune EPUB", "Dune", "Frank Herbert")]
    [TestCase("Frank.Herbert.Dune.Messiah.epub", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Dune 02 - Dune Messiah", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Dune - Dune Messiah epub", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Heretics (Dune) epub", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert Dune 1-6 Complete epub", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Dune (Books 1-6) epub", "Dune", "Frank Herbert")]
    [TestCase("Frank Herbert - Dune - Omnibus epub", "Dune", "Frank Herbert")]
    [TestCase("Stephen King - If It Bleeds epub", "It", "Stephen King")]
    [TestCase("Brian Someone - Dune epub", "Dune", "Frank Herbert")]
    public void Rejects_other_books_and_collections(string release, string title, string author) =>
        Assert.That(ReleaseTitle.Matches(release, title, author), Is.False);

    [TestCase("The Da Vinci Code Dan Brown epub", "The Da Vinci Code", "Dan Brown", "en")]
    [TestCase("DAN BROWN - THE DA VINCI CODE EPUB", "The Da Vinci Code", "Dan Brown", "en")]
    [TestCase("Armando Lucas Correa - The German Girl epub", "The German Girl", "Armando Lucas Correa", "en")]
    [TestCase("Neither Here nor There - Bill Bryson", "Neither Here nor There", "Bill Bryson", "en")]
    [TestCase("Dan Brown - Da Vinci Mysteriet DANISH epub", "The Da Vinci Code", "Dan Brown", "da")]
    [TestCase("Frank Herbert - Dune [ger] epub", "Dune", "Frank Herbert", "de")]
    [TestCase("Frank Herbert - Dune NOR epub", "Dune", "Frank Herbert", "no")]
    [TestCase("Andy_Weir_-_The_Martian-AUDiOBOOK-WEB-DK-2019-CRAViNGS_iNT", "The Martian", "Andy Weir", "da")]
    [TestCase("Andy_Weir_-_The_Martian-AUDiOBOOK-WEB-SE-2015-OLDSWE_iNT", "The Martian", "Andy Weir", "sv")]
    [TestCase("Andy_Weir_-_The_Martian-AUDiOBOOK-WEB-2015-GRP", "The Martian", "Andy Weir", "en")]
    public void Language_ignores_the_title_and_author(string release, string title, string author, string expected) =>
        Assert.That(ReleaseLanguage.Detect(release, title, author), Is.EqualTo(expected));

    [TestCase("Andy_Weir_-_The_Martian-AUDiOBOOK-WEB-DK-2019-CRAViNGS_iNT", true)]
    [TestCase("Andy_Weir_-_The_Martian_Ensam_Paa_Mars-AUDiOBOOK-WEB-SE-2015-OLDSWE_iNT", false)]
    [TestCase("James_Dashner_-_The_Martian_Files-AUDiOBOOK-WEB-2015-GRP", false)]
    public void Reads_scene_audiobook_names(string release, bool expected) =>
        Assert.That(ReleaseTitle.Matches(release, "The Martian", "Andy Weir"), Is.EqualTo(expected));

    [Test]
    public void Audiobook_words_are_not_an_ebook()
    {
        Assert.That(ReleaseService.IsOtherMediaType("Frank Herbert - Dune (Unabridged Audiobook)", MediaType.Book), Is.True);
        Assert.That(ReleaseService.IsOtherMediaType("Frank Herbert - Dune", MediaType.Book), Is.False);
        Assert.That(ReleaseService.IsOtherMediaType("Frank Herbert - Dune eBook", MediaType.Audiobook), Is.True);
        Assert.That(ReleaseService.IsOtherMediaType("Frank Herbert - Dune Unabridged", MediaType.Audiobook), Is.False);
    }

    [Test]
    public void Failed_import_keeps_the_old_files()
    {
        var folder = Directory.CreateTempSubdirectory("pagearr-place-").FullName;
        var source = Path.Combine(folder, "new.epub");
        var target = Path.Combine(folder, "book.epub");
        File.WriteAllText(source, "new");
        File.WriteAllText(target, "old");

        Assert.Throws<FileNotFoundException>(() => ImportService.Place([(source, target), (Path.Combine(folder, "gone.epub"), Path.Combine(folder, "b.epub"))]));
        Assert.That(File.ReadAllText(target), Is.EqualTo("old"));
        Assert.That(Directory.GetFiles(folder, "*.partial"), Is.Empty);

        ImportService.Place([(source, target)]);
        Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
        Assert.That(File.Exists(source), Is.True);
        ImportService.Place([(target, target)]);

        // The replaced file is offered to the recycle bin first, and stays when the bin refuses.
        Assert.Throws<IOException>(() => ImportService.Place([(source, target)], _ => throw new IOException("bin is gone")));
        Assert.That(File.Exists(target), Is.True);
        Assert.Throws<IOException>(() => DiskSpace.Ensure(folder, long.MaxValue / 2, 0));
        Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
        Directory.Delete(folder, recursive: true);
    }

    [Test]
    public void Alternate_titles_leave_out_shorter_longer_and_misplaced_ones()
    {
        string[] editions =
        [
            "Harry Potter and the Sorcerer's Stone", "Harry Potter and the Sorcerer's Stone: Illustrated", "Harry Potter", "Harry Potter",
            "Harry Potter Collection 1-7", "Harry Potter Collection 1-7", "Something Else", "Something Else",
        ];
        var titles = ReleaseTitle.Alternates("Harry Potter and the Philosopher's Stone", editions);
        Assert.That(titles, Is.EqualTo(new[] { "Harry Potter and the Sorcerer's Stone" }));
        Assert.That(ReleaseTitle.Alternates("Dune", ["Dune Messiah", "Dune Messiah", "Dune Messiah"]), Is.Empty);

        var book = new Book { Title = "Harry Potter and the Philosopher's Stone", AuthorName = "J. K. Rowling", AlternateTitles = titles[0] };
        Assert.That(ReleaseTitle.Matches("J.K. Rowling - Harry Potter and the Sorcerer's Stone (1998) [EPUB]", book), Is.True);
        Assert.That(ReleaseTitle.Matches("J.K. Rowling - Harry Potter and the Goblet of Fire [EPUB]", book), Is.False);
    }

    [TestCase("Author - Dune [EPUB]", "Dune", 1)]
    [TestCase("Author - Dune PROPER EPUB", "Dune", 2)]
    [TestCase("Author.Dune.REPACK2.EPUB", "Dune", 3)]
    [TestCase("Doris Lessing - A Proper Marriage EPUB", "A Proper Marriage", 1)]
    public void Reads_the_revision(string release, string title, int revision) =>
        Assert.That(ReleaseTitle.Revision(release, title), Is.EqualTo(revision));
}
