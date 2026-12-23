// SPDX-License-Identifier: AGPL-3.0-or-later
using Jellyfin.Plugin.StealthFin.Store;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.StealthFin.Tests;

/// <summary>The files of the accounts, also when the disk does not play along.</summary>
public sealed class PackageStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("stealthfin-test-").FullName;
    private readonly Guid _user = Guid.NewGuid();

    private string FileOfUser => Path.Combine(_folder, _user.ToString("N") + ".packages.json");

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ARestartedServerStillHasThePackage()
    {
        Assert.Equal(PackageAnswer.Stored, Put(NewStore(), 0, "a"));

        Assert.Equal("a", Read(NewStore()).Data);
        Assert.Equal(1, Read(NewStore()).Revision);
    }

    [Fact]
    public void AFailedSaveLeavesTheOldState()
    {
        var store = NewStore();
        Put(store, 0, "a");
        // The save cannot write its file while a folder has that name.
        Directory.CreateDirectory(FileOfUser + ".tmp");

        Assert.ThrowsAny<Exception>(() => Put(store, 1, "b"));

        Assert.Equal("a", Read(store).Data);
        Directory.Delete(FileOfUser + ".tmp");
        Assert.Equal(PackageAnswer.Stored, Put(store, 1, "b"));
        Assert.Equal("b", Read(NewStore()).Data);
    }

    [Fact]
    public void ADamagedFileIsKeptAside()
    {
        File.WriteAllText(FileOfUser, "{\"packages\":");

        Assert.Equal(0, Read(NewStore()).Revision);

        var copy = Assert.Single(Directory.GetFiles(_folder, "*.broken-*"));
        Assert.Equal("{\"packages\":", File.ReadAllText(copy));
    }

    [Fact]
    public void AFileThatCannotBeReadNowIsNotReplaced()
    {
        Put(NewStore(), 0, "a");
        var store = NewStore();
        using (new FileStream(FileOfUser, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Read(store));
            Assert.ThrowsAny<IOException>(() => Put(store, 0, "b"));
        }

        Assert.Equal("a", Read(store).Data);
        Assert.Empty(Directory.GetFiles(_folder, "*.broken-*"));
    }

    [Fact]
    public void ARefusedChangeWritesNothing()
    {
        Assert.Equal(PackageAnswer.Outdated, Put(NewStore(), 3, "a"));

        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void NothingIsLeftOfADeletedAccount()
    {
        var other = Guid.NewGuid();
        var store = NewStore();
        store.Write(other, d => DataPackages.Put(d, "clips", 0, "other"));
        Put(store, 0, "a");
        File.WriteAllText(FileOfUser + ".broken-1", "x");
        File.WriteAllText(FileOfUser + ".tmp", "x");

        store.Forget(_user);

        Assert.StartsWith(other.ToString("N"), Path.GetFileName(Assert.Single(Directory.GetFiles(_folder))), StringComparison.Ordinal);
        Assert.Equal(0, Read(store).Revision);
    }

    [Fact]
    public void WritersAtTheSameTimeLoseNothing()
    {
        var store = NewStore();
        Parallel.For(0, 40, _ =>
        {
            while (Put(store, Read(store).Revision, "a") != PackageAnswer.Stored)
            {
            }
        });

        Assert.Equal(40, Read(NewStore()).Revision);
    }

    private PackageStore NewStore() => new(_folder, NullLogger.Instance);

    private PackageAnswer Put(PackageStore store, long revision, string? data) =>
        store.Write(_user, d => DataPackages.Put(d, "clips", revision, data), r => r.Answer == PackageAnswer.Stored).Answer;

    private DataPackage Read(PackageStore store) => store.Read(_user, d => DataPackages.Of(d, "clips"));
}
