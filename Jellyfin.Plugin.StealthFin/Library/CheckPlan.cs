// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>
/// The titles of the device check for one account: what the administrator chose
/// and the account may see, and for every other format what the search found
/// among the titles the account may see. A title it may not see is treated in
/// every respect as if it did not exist, so nothing in the answer hints at it.
/// </summary>
public sealed class CheckPlan
{
    /// <summary>So many files of a format are tried one by one before the visible titles are asked for all at once.</summary>
    private const int FirstLook = 10;

    /// <summary>What was chosen by hand and what the search adds, by the place of the format; null for a gap.</summary>
    public Guid?[] Chosen { get; } = new Guid?[CheckFormats.All.Count];

    public Guid?[] Found { get; } = new Guid?[CheckFormats.All.Count];

    /// <summary>The answer: at most <see cref="DeviceCheckFilms.Most"/> titles, in the order the app should take them.</summary>
    public List<Guid> Films { get; private set; } = [];

    private readonly bool[] _isDoubtful = new bool[CheckFormats.All.Count];

    /// <summary>
    /// The formats that nothing the account may see has. Left out are those a
    /// visible file may have after all: one the server has not read yet, or one
    /// the search does not pick because of its kind.
    /// </summary>
    public IEnumerable<int> Missing =>
        Enumerable.Range(0, CheckFormats.All.Count).Where(f => Chosen[f] is null && Found[f] is null && !_isDoubtful[f]);

    /// <param name="list">The ordered list of 0.30.0: a title counts for each format that none before it has.</param>
    /// <param name="choices">The titles chosen for a single format, by its place. They go before the list.</param>
    /// <param name="maskOf">The formats of a chosen title, only from the versions the account may see.</param>
    /// <param name="mayPlay">Whether the account may see a chosen title.</param>
    /// <param name="finds">What the search found, null if it does not count (switched off, or not done yet).</param>
    /// <param name="titleOf">The title under which the account may see a found file, null if it may not see the file.</param>
    /// <param name="isReadable">Whether a device can read a found file as it is.</param>
    /// <param name="visible">The ids of all titles the account may see. Slow, so only asked for when the first look finds nothing.</param>
    public static CheckPlan Make(
        IReadOnlyList<Guid> list,
        IReadOnlyDictionary<int, Guid> choices,
        Func<Guid, uint> maskOf,
        Func<Guid, bool> mayPlay,
        CheckFinds? finds,
        Func<CheckFind, Guid?> titleOf,
        Func<CheckFind, bool> isReadable,
        Func<IReadOnlySet<Guid>> visible)
    {
        var plan = new CheckPlan();
        var masks = new Dictionary<Guid, uint>();
        var byHand = new List<Guid>();
        foreach (var id in choices.OrderBy(c => c.Key).Select(c => c.Value).Concat(list).Distinct())
        {
            if (mayPlay(id))
            {
                byHand.Add(id);
                masks[id] = maskOf(id);
            }
        }

        foreach (var (format, id) in choices)
        {
            if (masks.TryGetValue(id, out var mask) && CheckFormats.Has(mask, format))
            {
                plan.Chosen[format] = id;
            }
        }

        foreach (var id in list.Where(masks.ContainsKey))
        {
            foreach (var format in CheckFormats.Of(masks[id]))
            {
                plan.Chosen[format] ??= id;
            }
        }

        if (finds is not null)
        {
            plan.Search(finds, titleOf, isReadable, visible, masks);
        }

        plan.Arrange(byHand, masks);
        return plan;
    }

    private void Search(
        CheckFinds finds,
        Func<CheckFind, Guid?> titleOf,
        Func<CheckFind, bool> isReadable,
        Func<IReadOnlySet<Guid>> visible,
        Dictionary<Guid, uint> masks)
    {
        var titles = new Dictionary<CheckFind, Guid?>();
        var picked = new List<CheckFind>();
        IReadOnlySet<Guid>? all = null;
        Guid? TitleOf(CheckFind find) => titles.TryGetValue(find, out var title) ? title : titles[find] = titleOf(find);

        // Those of the files the account may see, in their order.
        IEnumerable<CheckFind> Visible(IReadOnlyList<CheckFind> files)
        {
            for (var i = 0; i < files.Count; i++)
            {
                if (i >= FirstLook)
                {
                    all ??= visible();
                }

                if ((i < FirstLook || all!.Contains(files[i].Id) || all.Contains(files[i].FileId)) && TitleOf(files[i]) is not null)
                {
                    yield return files[i];
                }
            }
        }

        for (var format = 0; format < Chosen.Length; format++)
        {
            if (Chosen[format] is not null)
            {
                continue;
            }

            CheckFind? best = null;
            foreach (var find in Visible(finds.For(format)))
            {
                if (isReadable(find))
                {
                    best = find;
                    break;
                }

                _isDoubtful[format] = true;
            }

            if (best is null)
            {
                _isDoubtful[format] = _isDoubtful[format] || Visible(finds.DoubtfulFor(format)).Any();
                continue;
            }

            // One film for two formats makes the check shorter, if it suits as well as the best one.
            var rank = best.RankFor(format);
            var shared = picked.Find(p => CheckFormats.Has(p.Mask, format) && p.RankFor(format) <= rank);
            var take = shared ?? best;
            if (shared is null)
            {
                picked.Add(best);
            }

            var id = TitleOf(take)!.Value;
            Found[format] = id;
            masks[id] = masks.GetValueOrDefault(id) | take.Mask;
        }
    }

    /// <summary>
    /// The order of the titles. The app takes for each format the first one
    /// that has it, so the title of a format has to stand before every other
    /// one with this format. Where two titles would each have to come first,
    /// the one chosen by hand does.
    /// </summary>
    private void Arrange(List<Guid> byHand, Dictionary<Guid, uint> masks)
    {
        var needed = Chosen.Concat(Found).OfType<Guid>().ToHashSet();
        var titles = byHand.Concat(Found.OfType<Guid>()).Distinct().ToList();
        // One title per format is enough and always fits; the others go first when there are too many.
        for (var i = titles.Count - 1; i >= 0 && titles.Count > DeviceCheckFilms.Most; i--)
        {
            if (!needed.Contains(titles[i]))
            {
                titles.RemoveAt(i);
            }
        }

        bool MustWait(Guid title, Guid?[] owners) =>
            CheckFormats.Of(masks[title]).Any(f => owners[f] is Guid owner && owner != title && titles.Contains(owner));

        while (titles.Count > 0)
        {
            var next = titles.FindIndex(t => !MustWait(t, Chosen) && !MustWait(t, Found));
            next = next >= 0 ? next : titles.FindIndex(t => !MustWait(t, Chosen));
            next = Math.Max(next, 0);
            Films.Add(titles[next]);
            titles.RemoveAt(next);
        }
    }
}
