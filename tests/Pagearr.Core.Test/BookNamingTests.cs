using Pagearr.Core.Books;

namespace Pagearr.Core.Test;

public class BookNamingTests
{
    private static readonly Book Dune = new() { AuthorName = "Frank Herbert", Title = "Dune: Part/One", Year = 1965 };

    [Test]
    public void Defaults_keep_the_names_Pagearr_always_used()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BookNaming.FileNamesFor(NamingOptions.Default, Dune, ["x.EPUB"]), Is.EqualTo(new[] { "Frank Herbert - Dune- Part One.epub" }));
            Assert.That(BookNaming.FileNamesFor(NamingOptions.Default, Dune, ["a.mp3", "b.mp3"])[1], Is.EqualTo("Frank Herbert - Dune- Part One - Part 02.mp3"));
            Assert.That(BookNaming.AuthorFolder(NamingOptions.Default, Dune), Is.EqualTo("Frank Herbert"));
            Assert.That(BookNaming.BookFolder(NamingOptions.Default, Dune), Is.EqualTo("Dune- Part One (1965)"));
            Assert.That(BookNaming.BookFolder(NamingOptions.Default, Dune with { Year = null }), Is.EqualTo("Dune- Part One"), "no empty brackets");
            Assert.That(BookNaming.Validate(NamingOptions.Default), Is.Empty);
        });
    }

    [Test]
    public void Long_titles_never_cost_the_part_number()
    {
        var names = BookNaming.FileNamesFor(NamingOptions.Default, Dune with { Title = new string('x', 400) }, [.. Enumerable.Range(1, 120).Select(i => $"{i}.mp3")]);
        Assert.Multiple(() =>
        {
            Assert.That(names.Distinct().Count(), Is.EqualTo(120));
            Assert.That(names[0], Does.EndWith(" - Part 001.mp3"));
            Assert.That(names.Max(n => n.Length), Is.LessThanOrEqualTo(154));
        });
    }

    [Test]
    public void Keeps_original_names_unless_they_collide()
    {
        var off = NamingOptions.Default with { RenameBooks = false };
        Assert.Multiple(() =>
        {
            Assert.That(BookNaming.FileNamesFor(off, Dune, ["/d/one.mp3", "/d/two.mp3"]), Is.EqualTo(new[] { "one.mp3", "two.mp3" }));
            Assert.That(BookNaming.FileNamesFor(off, Dune, ["/d/cd1/01.mp3", "/d/cd2/01.mp3"])[0], Does.EndWith("Part 01.mp3"));
        });
    }

    [TestCase("{Book Title}", "{Part}")]
    [TestCase("{Part}", "{Book Title}")]
    [TestCase("{Book Title}{Part}{Nope}", "Unknown token")]
    [TestCase("{Book Title}{Part", "Every {")]
    [TestCase("a/{Book Title}{Part}", "Folders")]
    [TestCase("..\\{Book Title}{Part}", "Folders")]
    [TestCase("", "{Book Title}")]
    public void Refuses_unusable_formats(string format, string message) =>
        Assert.That(BookNaming.Validate(NamingOptions.Default with { StandardBookFormat = format })["standardBookFormat"][0], Does.Contain(message));

    [Test]
    public void Episodes_keep_their_old_name_by_default()
    {
        var day = new DateTime(2026, 1, 4);
        Assert.That(BookNaming.EpisodeFile(NamingOptions.Default, "Pod", "A: b", day, "x"), Is.EqualTo("2026-01-04 - A- b"));
        Assert.That(BookNaming.EpisodeFile(NamingOptions.Default, "Pod", "A", null, "x"), Is.EqualTo("A"));
        Assert.That(BookNaming.EpisodeFile(NamingOptions.Default with { StandardEpisodeFormat = "{Podcast Title} - {Episode Title}" }, "Pod", "A", day, "x"), Is.EqualTo("Pod - A"));
        Assert.That(BookNaming.Validate(NamingOptions.Default with { StandardEpisodeFormat = "{Book Title}" }), Contains.Key("standardEpisodeFormat"));
    }
}
