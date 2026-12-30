// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Api;
using Jellyfin.Plugin.StealthFin.Library;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>What an account gets from the choices and from the search.</summary>
public class CheckPlanTests
{
    private const string H264 = "picture.H264.SDR";
    private const string Hevc = "picture.HEVC.SDR";
    private const string Hdr = "picture.HEVC.HDR10";
    private const string Ac3 = "sound.AC3";
    private const string Aac = "sound.AAC";

    /// <summary>What every title of the library is good for.</summary>
    private readonly Dictionary<Guid, uint> _library = new();
    private readonly HashSet<Guid> _hidden = new();

    /// <summary>Entries that are not simply a title with one file.</summary>
    private readonly List<CheckFind> _more = new();
    private readonly HashSet<Guid> _unreadable = new();
    private readonly List<Guid> _list = new();
    private readonly Dictionary<int, Guid> _choices = new();
    private int _asked;
    private int _askedForAll;

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:x12}");

    private static string N(int n) => Id(n).ToString("N");

    private static uint Mask(params string[] formats) => formats.Aggregate(0u, (mask, f) => mask | (1u << CheckFormats.PlaceOf(f)));

    private void Add(int n, params string[] formats) => _library[Id(n)] = Mask(formats);

    private void Choose(string format, int n) => _choices[CheckFormats.PlaceOf(format)] = Id(n);

    private bool MaySee(Guid id)
    {
        _asked++;
        return (_library.ContainsKey(id) || _more.Any(f => f.FileId == id)) && !_hidden.Contains(id);
    }

    private Guid? TitleOf(CheckFind find) =>
        !MaySee(find.FileId) ? null : find.Id == find.FileId || MaySee(find.Id) ? find.Id : find.FileId;

    /// <summary>A title counts with its own file and with those versions of it that are visible, like the reader does it.</summary>
    private uint MaskOf(Guid id) => _more.Where(f => f.Id == id && !_hidden.Contains(f.FileId))
        .Aggregate(_library.GetValueOrDefault(id), (mask, f) => mask | f.Mask);

    /// <summary>The bit rate is the number of the title, so the lower one is the better one.</summary>
    private CheckPlan Plan(bool hasSearched = true) => CheckPlan.Make(
        _list,
        _choices,
        MaskOf,
        MaySee,
        hasSearched ? new CheckFinds(_library.Select(t => new CheckFind(t.Key, t.Key, t.Value, 0, Convert.ToInt32(t.Key.ToString("N")[20..], 16))).Concat(_more)) : null,
        TitleOf,
        find => !_unreadable.Contains(find.FileId),
        () =>
        {
            _askedForAll++;
            return _library.Keys.Concat(_more.Select(f => f.FileId)).Where(id => !_hidden.Contains(id)).ToHashSet();
        });

    private string Answer(bool isCertain = true) => StealthFinController.CheckAnswer(Plan(), isCertain).ToJsonString();

    private static IEnumerable<string> Missing(CheckPlan plan) => plan.Missing.Select(i => CheckFormats.All[i]);

    [Fact]
    public void WithoutASearchTheAnswerIsTheOneOfTheOldVersion()
    {
        Add(1, H264, Aac);
        Add(2, H264, Aac);
        Add(3, Hdr, Ac3);
        _list.AddRange([Id(3), Id(2), Id(9), Id(1)]);
        var answer = StealthFinController.CheckAnswer(Plan(hasSearched: false), isCertain: false).ToJsonString();
        Assert.Equal($$"""{"films":["{{N(3)}}","{{N(2)}}","{{N(1)}}"]}""", answer);

        _list.Clear();
        Assert.Equal("""{"films":[]}""", StealthFinController.CheckAnswer(Plan(hasSearched: false), isCertain: false).ToJsonString());
    }

    [Fact]
    public void WhatIsChosenGoesFirstAndTheRestIsAdded()
    {
        Add(1, H264, Aac);
        Add(2, H264, Aac);
        Add(3, Hdr, Ac3);
        _list.Add(Id(2));
        var plan = Plan();
        Assert.Equal([Id(2), Id(3)], plan.Films);
        Assert.Equal(Id(2), plan.Chosen[CheckFormats.PlaceOf(H264)]);
        Assert.Null(plan.Found[CheckFormats.PlaceOf(H264)]);
        Assert.Equal(Id(3), plan.Found[CheckFormats.PlaceOf(Ac3)]);
    }

    [Fact]
    public void AChoiceForAFormatGoesBeforeTheList()
    {
        Add(1, H264, Aac);
        Add(2, H264, Aac);
        _list.Add(Id(1));
        Choose(H264, 2);
        var plan = Plan();
        Assert.Equal(Id(2), plan.Chosen[CheckFormats.PlaceOf(H264)]);
        Assert.Equal(Id(1), plan.Chosen[CheckFormats.PlaceOf(Aac)]);
        Assert.Equal(2, plan.Films.Count);
    }

    /// <summary>The app takes the first title that has the format.</summary>
    [Fact]
    public void TheTitleOfAFormatStandsBeforeTheOthersWithIt()
    {
        Add(1, H264, Aac);
        Add(2, Hdr, Aac);
        Choose(Hdr, 2);
        Choose(Aac, 1);
        Assert.Equal([Id(1), Id(2)], Plan(hasSearched: false).Films);
        _choices.Remove(CheckFormats.PlaceOf(Aac));
        Assert.Equal([Id(1), Id(2)], Plan().Films);
    }

    [Fact]
    public void WhereBothWouldHaveToComeFirstTheChosenOneDoes()
    {
        Add(1, Hdr, Aac);
        Add(2, Hdr, Aac);
        Choose(Hdr, 2);
        Assert.Equal([Id(2), Id(1)], Plan().Films);
    }

    [Fact]
    public void AChosenTitleThatIsNotVisibleIsReplaced()
    {
        Add(1, Hdr, Ac3);
        Add(2, Hdr, Ac3);
        Choose(Hdr, 1);
        _list.Add(Id(1));
        _hidden.Add(Id(1));
        Assert.Equal([Id(2)], Plan().Films);
        _hidden.Clear();
        Assert.Equal([Id(1)], Plan().Films);
    }

    [Fact]
    public void AChosenTitleThatHasLostItsFormatStaysAndGetsHelp()
    {
        Add(1, H264, Aac);
        Add(2, Hdr, Aac);
        Choose(Hdr, 1);
        var plan = Plan();
        Assert.Null(plan.Chosen[CheckFormats.PlaceOf(Hdr)]);
        Assert.Equal(Id(2), plan.Found[CheckFormats.PlaceOf(Hdr)]);
        Assert.Equal(2, plan.Films.Count);
    }

    [Fact]
    public void AFoundTitleThatIsNotVisibleIsReplacedToo()
    {
        Add(1, Hdr);
        Add(2, Hdr);
        _hidden.Add(Id(1));
        Assert.Equal([Id(2)], Plan().Films);
    }

    /// <summary>The answer is the same to the letter whether a title is not visible or not there at all.</summary>
    [Fact]
    public void TheAnswerDoesNotTellThatATitleIsHidden()
    {
        Add(1, H264, Aac);
        Add(2, Hdr, Ac3);
        Add(3, H264, Ac3);
        Choose(Hdr, 2);
        _list.AddRange([Id(2), Id(3)]);
        _hidden.UnionWith([Id(2), Id(3)]);
        var hidden = Answer();
        _library.Remove(Id(2));
        _library.Remove(Id(3));
        _hidden.Clear();
        Assert.Equal(Answer(), hidden);
        Assert.Contains($"\"{Hdr}\"", hidden);
        Assert.DoesNotContain(N(2), hidden);
    }

    [Fact]
    public void OnlyACompleteSearchTellsWhatIsMissing()
    {
        Add(1, H264, Aac);
        Assert.DoesNotContain("notFound", Answer(isCertain: false));
        var gaps = Missing(Plan()).ToList();
        Assert.Equal(CheckFormats.All.Count - 2, gaps.Count);
        Assert.DoesNotContain(H264, gaps);
        Assert.Contains("\"notFound\":[\"picture.HEVC.SDR\",", Answer());
    }

    [Fact]
    public void WhenAllIsFoundTheListOfWhatIsMissingIsEmpty()
    {
        Add(1, CheckFormats.All.ToArray());
        Assert.Equal($$"""{"films":["{{N(1)}}"],"notFound":[]}""", Answer());
    }

    [Fact]
    public void OneFilmIsTakenForSeveralFormatsIfItSuitsAsWell()
    {
        Add(1, H264, Aac);
        Add(2, Hevc, Aac, Ac3);
        Assert.Equal([Id(1), Id(2)], Plan().Films);
        Assert.Equal(Id(1), Plan().Found[CheckFormats.PlaceOf(Aac)]);
    }

    [Fact]
    public void ThereAreNeverMoreThanThirtyAndEveryFormatKeepsItsTitle()
    {
        for (var i = 1; i <= 30; i++)
        {
            Add(i, H264);
            _list.Add(Id(i));
        }

        for (var i = 1; i < CheckFormats.All.Count; i++)
        {
            Add(100 + i, CheckFormats.All[i]);
        }

        var plan = Plan();
        Assert.Equal(30, plan.Films.Count);
        Assert.Empty(plan.Missing);
        Assert.Equal([Id(1), Id(2), Id(3)], plan.Films.Take(3));
        Assert.All(plan.Found.OfType<Guid>(), id => Assert.Contains(id, plan.Films));
    }

    /// <summary>An account that may see little must not make the server look at every title.</summary>
    [Fact]
    public void ManyHiddenTitlesAreNotAskedOneByOne()
    {
        for (var i = 1; i <= 5000; i++)
        {
            Add(i, H264, Hdr);
            _hidden.Add(Id(i));
        }

        Add(6000, H264);
        var plan = Plan();
        Assert.Equal([Id(6000)], plan.Films);
        Assert.Equal(1, _askedForAll);
        Assert.InRange(_asked, 1, 50);
        Assert.Contains(Hdr, Missing(plan));
    }

    /// <summary>A visible title with a version in a library the account does not have.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheAnswerDoesNotTellThatAVersionIsHidden(bool isChosen)
    {
        Add(1, H264, Aac);
        _more.Add(new CheckFind(Id(1), Id(2), Mask(Hdr, Ac3), 0, 5, Mask(Hevc)));
        if (isChosen)
        {
            Choose(H264, 1);
            Choose(Hdr, 1);
            _list.Add(Id(1));
        }

        Assert.DoesNotContain($"\"{Hdr}\"", Answer());
        _hidden.Add(Id(2));
        var hidden = Answer();
        _more.Clear();
        _hidden.Clear();
        Assert.Equal(Answer(), hidden);
        Assert.Contains($"\"{Hdr}\"", hidden);
        Assert.Contains($"\"{Ac3}\"", hidden);
        Assert.Contains($"\"{Hevc}\"", hidden);
        Assert.DoesNotContain(N(2), hidden);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    public void AVersionIsFoundThoughItsTitleIsHidden(int hiddenBefore)
    {
        for (var i = 1; i <= hiddenBefore; i++)
        {
            Add(i, Hdr);
            _hidden.Add(Id(i));
        }

        _hidden.Add(Id(100));
        _more.Add(new CheckFind(Id(100), Id(101), Mask(Hdr), 0, 1000));
        var plan = Plan();
        Assert.Equal([Id(101)], plan.Films);
        Assert.DoesNotContain(Hdr, Missing(plan));
    }

    [Fact]
    public void AFormatInDoubtIsNotCalledMissing()
    {
        Add(1, H264, Aac);
        _more.Add(new CheckFind(Id(2), Id(2), 0, 0, 5, Mask(Hdr)));
        Assert.DoesNotContain(Hdr, Missing(Plan()));
        Assert.Contains(Ac3, Missing(Plan()));
        Assert.Equal([Id(1)], Plan().Films);

        // To an account that may not see the file nothing is in doubt.
        _hidden.Add(Id(2));
        Assert.Contains(Hdr, Missing(Plan()));
    }

    [Fact]
    public void AFileNoDeviceReadsIsNotGivenAndItsFormatIsNotCalledMissing()
    {
        Add(1, Hdr);
        _unreadable.Add(Id(1));
        Assert.Empty(Plan().Films);
        Assert.DoesNotContain(Hdr, Missing(Plan()));
        Add(2, Hdr);
        Assert.Equal([Id(2)], Plan().Films);
    }
}
