// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Reflection;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.StealthFin.Configuration;
using Jellyfin.Plugin.StealthFin.Library;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>When the search runs, and when its gaps count.</summary>
public class CheckFilmSearchTests
{
    private static readonly User Viewer = new("viewer", "a", "b");
    private static readonly PluginConfiguration On = new();
    private static readonly int H264 = CheckFormats.PlaceOf("picture.H264.SDR");

    private readonly FakeReader _reader = new();
    private readonly LibraryStub _library;
    private readonly CheckFilmSearch _search;

    public CheckFilmSearchTests()
    {
        var library = DispatchProxy.Create<ILibraryManager, LibraryStub>();
        _library = (LibraryStub)(object)library;
        _search = new CheckFilmSearch(library, _reader, NullLogger<CheckFilmSearch>.Instance);
    }

    private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

    [Fact]
    public async Task GapsCountOnlyAfterACompleteSearch()
    {
        var (before, isCertain) = _search.For(Viewer, On);
        Assert.Empty(before.Films);
        Assert.False(isCertain);

        await _search.Start();
        var (after, isCertainNow) = _search.For(Viewer, On);
        Assert.Equal([Id(1)], after.Films);
        Assert.True(isCertainNow);
        Assert.NotNull(_search.Now().FinishedAt);
        Assert.Equal(1200, _search.Now().Done);
    }

    [Fact]
    public async Task ALargeLibraryIsReadInParts()
    {
        await _search.Start();
        Assert.Equal([500, 500, 200], _reader.Parts);
    }

    [Fact]
    public async Task AChangeOfTheLibraryKeepsTheFilmsButNotTheGaps()
    {
        await _search.Start();
        _search.Changed();
        var (plan, isCertain) = _search.For(Viewer, On);
        Assert.Equal([Id(1)], plan.Films);
        Assert.False(isCertain);
        await _search.Start();
        Assert.True(_search.For(Viewer, On).IsCertain);
    }

    [Fact]
    public async Task AChangeDuringTheSearchLeavesTheGapsOpen()
    {
        _reader.OnRead = _ => _search.Changed();
        await _search.Start();
        Assert.False(_search.For(Viewer, On).IsCertain);
    }

    [Fact]
    public async Task WhileTheServerScansTheGapsDoNotCount()
    {
        await _search.Start();
        _library.IsScanning = true;
        Assert.False(_search.For(Viewer, On).IsCertain);
    }

    [Fact]
    public async Task AStoppedSearchKeepsTheEarlierResult()
    {
        await _search.Start();
        var finished = _search.Now().FinishedAt;
        _search.Changed();
        _reader.Mask = 0;
        _reader.OnRead = _ => _search.Stop();
        await _search.Start();
        Assert.Equal(3 + 1, _reader.Parts.Count);
        Assert.Equal(finished, _search.Now().FinishedAt);
        Assert.False(_search.Now().IsRunning);
        var (plan, isCertain) = _search.For(Viewer, On);
        Assert.Equal([Id(1)], plan.Films);
        Assert.False(isCertain);
    }

    [Fact]
    public async Task AFailedSearchSaysSoAndFindsNothingMissing()
    {
        _reader.OnRead = part => throw new InvalidOperationException("no database");
        await _search.Start();
        Assert.True(_search.Now().HasFailed);
        Assert.False(_search.Now().IsRunning);
        Assert.False(_search.For(Viewer, On).IsCertain);
    }

    /// <summary>The answer is there at once while a search runs, and a second start does not make a second search.</summary>
    [Fact]
    public async Task NobodyWaitsForTheSearch()
    {
        var gate = new TaskCompletionSource();
        _reader.OnReadAsync = gate.Task;
        var first = _search.Start();
        var second = _search.Start();
        Assert.Same(first, second);
        Assert.False(_search.For(Viewer, On).IsCertain);
        Assert.True(_search.Now().IsRunning);
        gate.SetResult();
        await first;
        Assert.True(_search.For(Viewer, On).IsCertain);
    }

    [Fact]
    public async Task SwitchedOffOnlyWhatIsChosenCounts()
    {
        await _search.Start();
        var off = new PluginConfiguration
        {
            DeviceCheckSearch = false,
            DeviceCheckChoices = [new() { Format = "picture.H264.SDR", Film = Id(7).ToString("N") }],
        };
        var (plan, isCertain) = _search.For(Viewer, off);
        Assert.Equal([Id(7)], plan.Films);
        Assert.False(isCertain);
        off.DeviceCheckChoices = [];
        Assert.Empty(_search.For(Viewer, off).Plan.Films);
    }

    [Fact]
    public async Task SuggestionsAreOnlyWhatTheAccountMaySee()
    {
        Assert.Empty(_search.Suggestions(Viewer, H264, 3));
        await _search.Start();
        _reader.Hidden.Add(Id(2));
        Assert.Equal([Id(1), Id(3), Id(4)], _search.Suggestions(Viewer, H264, 3));
        Assert.Equal([Id(1)], _search.FormatsOf(Viewer, [Id(1), Id(2)]).Keys);
    }

    [Fact]
    public void ASearchStartsByItselfOnlyAfterAQuietChange()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var longAgo = now.AddHours(-5);
        Assert.True(CheckFilmSearch.IsDue(now, longAgo, DateTime.MinValue, null, true));
        Assert.True(CheckFilmSearch.IsDue(now, longAgo, DateTime.MinValue, longAgo, true));
        Assert.False(CheckFilmSearch.IsDue(now, longAgo, DateTime.MinValue, longAgo, false));
        Assert.False(CheckFilmSearch.IsDue(now, now.AddSeconds(-30), DateTime.MinValue, longAgo, true));
        Assert.False(CheckFilmSearch.IsDue(now, longAgo, DateTime.MinValue, now.AddMinutes(-5), true));
        Assert.False(CheckFilmSearch.IsDue(now, longAgo, now.AddMinutes(1), null, true));
    }

    /// <summary>A library with 1200 films in H.264, the first one the best.</summary>
    private sealed class FakeReader() : CheckFilmReader(null!, null!, NullLogger<CheckFilmReader>.Instance)
    {
        public List<int> Parts { get; } = new();

        public HashSet<Guid> Hidden { get; } = new();

        public uint Mask { get; set; } = 1u << H264;

        public Action<IReadOnlyList<Entry>>? OnRead { get; set; }

        public Task OnReadAsync { get; set; } = Task.CompletedTask;

        public override Task<IReadOnlyList<Entry>> TitlesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Entry>>(Enumerable.Range(1, 1200).Select(n => new Entry(Id(n), false, [])).ToList());

        public override async Task<IReadOnlyList<CheckFind>> ReadAsync(IReadOnlyList<Entry> titles, CancellationToken cancellationToken)
        {
            await OnReadAsync;
            Parts.Add(titles.Count);
            OnRead?.Invoke(titles);
            return titles.Select(t => new CheckFind(t.Id, t.Id, Mask, 0, 1000)).ToList();
        }

        public override uint MaskOf(Guid id, User user) => 1u << H264;

        public override bool MayPlay(Guid id, User user) => !Hidden.Contains(id);

        public override Guid? TitleOf(CheckFind find, User user) => Hidden.Contains(find.Id) ? null : find.Id;

        public override bool IsReadable(CheckFind find) => true;

        public override IReadOnlySet<Guid> VisibleTo(User user) => new HashSet<Guid>();
    }

    public class LibraryStub : DispatchProxy
    {
        public bool IsScanning { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == "get_IsScanRunning" ? IsScanning : throw new NotSupportedException(targetMethod.Name);
    }
}
