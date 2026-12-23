// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Jellyfin.Plugin.StealthFin.Library;

/// <summary>What is kept about one film or episode: its range kind (null: no video stream or no known range) and, for an episode, its series.</summary>
public sealed record RangeEntry(string? Kind, Guid? SeriesId);

/// <summary>
/// The ranges of items, in memory, until the library reports a change. Nothing
/// in it depends on an account. Every access, the checks and the writes of
/// the reader and the changes the library reports, goes through one lock. While
/// a reader is reading, the items the library changes meanwhile are noted and
/// left out of what the reader stores; the rest of its work is kept.
/// </summary>
public sealed class RangeCache
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, RangeEntry> _entries = new();
    private readonly HashSet<Guid> _changed = new();
    private readonly HashSet<Guid> _changedSeries = new();
    private bool _reading;
    private bool _clearedWhileReading;

    /// <summary>How many items are kept.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// The kept entries of the given items (a copy, so a later change does not
    /// take an item out of the answer being built) and the items not kept.
    /// </summary>
    public (Dictionary<Guid, RangeEntry> Known, List<Guid> Missing) Look(IEnumerable<Guid> ids)
    {
        var known = new Dictionary<Guid, RangeEntry>();
        var missing = new List<Guid>();
        lock (_gate)
        {
            foreach (var id in ids)
            {
                if (_entries.TryGetValue(id, out var entry))
                {
                    known[id] = entry;
                }
                else
                {
                    missing.Add(id);
                }
            }
        }

        return (known, missing);
    }

    /// <summary>A reader starts: changes from now on are noted.</summary>
    public void BeginRead()
    {
        lock (_gate)
        {
            _reading = true;
            _changed.Clear();
            _changedSeries.Clear();
            _clearedWhileReading = false;
        }
    }

    /// <summary>
    /// The reader is done: stores what it read, except the items changed
    /// meanwhile (and the episodes of a series removed meanwhile). Pass null
    /// when the read failed.
    /// </summary>
    public void EndRead(IReadOnlyDictionary<Guid, RangeEntry>? fresh)
    {
        lock (_gate)
        {
            if (fresh is not null && !_clearedWhileReading)
            {
                foreach (var (id, entry) in fresh)
                {
                    if (!_changed.Contains(id) && !(entry.SeriesId is Guid s && _changedSeries.Contains(s)))
                    {
                        _entries[id] = entry;
                    }
                }
            }

            _reading = false;
            _changed.Clear();
            _changedSeries.Clear();
            _clearedWhileReading = false;
        }
    }

    /// <summary>An item was added, changed or removed: forget it.</summary>
    public void Changed(Guid id)
    {
        lock (_gate)
        {
            _entries.Remove(id);
            if (_reading)
            {
                _changed.Add(id);
            }
        }
    }

    /// <summary>A series was removed: forget its episodes too.</summary>
    public void SeriesRemoved(Guid seriesId)
    {
        lock (_gate)
        {
            _entries.Remove(seriesId);
            foreach (var id in _entries.Where(e => e.Value.SeriesId == seriesId).Select(e => e.Key).ToList())
            {
                _entries.Remove(id);
            }

            if (_reading)
            {
                _changed.Add(seriesId);
                _changedSeries.Add(seriesId);
            }
        }
    }

    /// <summary>A folder other than a series (season, collection, library) was removed: its items are not known here, so forget everything.</summary>
    public void FolderRemoved()
    {
        lock (_gate)
        {
            _entries.Clear();
            if (_reading)
            {
                _clearedWhileReading = true;
            }
        }
    }
}
