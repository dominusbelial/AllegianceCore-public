using Allegiance.Update.Remodel;
using static Allegiance.Update.Tests.RemodelPackBench;

namespace Allegiance.Update.Tests;

/// <summary>RP1 — download, install, switch and remove, against a server on this machine.</summary>
public sealed class RemodelPackServiceTests : IDisposable
{
    private readonly RemodelPackBench _bench = new();
    public void Dispose() => _bench.Dispose();

    private string[] Left() => Directory.Exists(_bench.Root) ? [.. Directory.EnumerateFileSystemEntries(_bench.Root).Select(Path.GetFileName).Order()!] : [];

    [Fact]
    public async Task A_pack_is_downloaded_installed_and_used_after_a_restart()
    {
        string pack = _bench.Pack("pack");
        var manifest = _bench.Publish(pack);
        var service = await _bench.Looked();
        Assert.Equal((RemodelLook.Published, "1.0.0", null), (service.Status.Look, service.Status.Standard!.Version, service.Status.Full));
        await Task.Delay(50);
        Assert.Equal(2, _bench.Host.Requests.Count);   // looking fetches the two descriptions and nothing else
        Assert.Empty(Left());

        var done = await _bench.Install(service);
        Assert.Equal((RemodelPhase.Idle, "", true), (done.Phase, done.Problem, done.RestartNeeded));
        Assert.Equal("1.0.0", done.Installed!.Version);
        Assert.False(Directory.Exists(_bench.Store.Work));
        string folder = _bench.Restart(out string? problem);
        Assert.Null(problem);
        Same(pack, folder);
        Assert.All(manifest.Parts, p => Assert.Equal(1, _bench.Host.Count(p.Name)));
        // No name, no version, no language, no cookie: only what HTTP itself needs.
        Assert.All(_bench.Host.Requests, r => Assert.All(r.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1), h => Assert.StartsWith("Host: ", h)));
        Assert.False(_bench.Service(folder).Status.RestartNeeded);
    }

    [Fact]
    public async Task Nothing_published_and_no_key_and_no_server_are_told_apart()
    {
        Assert.Equal(RemodelLook.NotPublished, (await _bench.Looked()).Status.Look);
        var keyless = _bench.Service(key: null);
        keyless.Look();
        Assert.Equal(RemodelLook.NoKey, keyless.Status.Look);
        _bench.Host.Fail = _ => 503;
        Assert.Equal(RemodelLook.Unreachable, (await _bench.Looked()).Status.Look);
        Assert.Empty(Left());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_broken_line_is_picked_up_where_it_broke_or_from_the_start_when_the_server_knows_no_ranges(bool ranges)
    {
        string pack = _bench.Pack("pack");
        var manifest = _bench.Publish(pack);
        var service = await _bench.Looked();
        (_bench.Host.Ranges, _bench.Host.BreakAfter, _bench.Host.Breaks) = (ranges, 60_000, 2);
        Assert.Equal("", (await _bench.Install(service)).Problem);
        Same(pack, _bench.Restart(out _));
        string[] first = [.. _bench.Host.Requests.Where(r => r.Contains(manifest.Parts[0].Name))];
        Assert.Equal(ranges ? 2 : 3, first.Length);   // with ranges the second break falls into the next part
        Assert.DoesNotContain("Range:", first[0]);
        Assert.Contains("Range: bytes=", first[1]);
    }

    [Fact]
    public async Task A_silent_server_does_not_hold_the_download_for_ever()
    {
        _bench.Publish(_bench.Pack("pack"));
        var service = _bench.Service(silence: TimeSpan.FromMilliseconds(150));
        service.Look();
        await Until(service, s => s.Look == RemodelLook.Published);
        _bench.Host.SlowMilliseconds = 60_000;
        service.Start(RemodelPackKind.Standard);
        var stopped = await Until(service, s => s.Phase == RemodelPhase.Failed);
        Assert.Equal("The connection broke off.", stopped.Problem);
        _bench.Host.SlowMilliseconds = 0;
        service.Resume();
        Assert.Equal((RemodelPhase.Idle, ""), await Until(service, s => !s.Busy) is var end ? (end.Phase, end.Problem) : default);
        Assert.NotNull(service.Status.Installed);
    }

    [Fact]
    public async Task A_pause_stops_the_download_and_a_restart_of_the_game_keeps_it_paused_then_it_goes_on()
    {
        string pack = _bench.Pack("pack");
        var manifest = _bench.Publish(pack);
        var service = await _bench.Looked();
        _bench.Host.SlowMilliseconds = 20;
        service.Start(RemodelPackKind.Standard);
        await Until(service, s => s.Done > manifest.Parts[0].Size + 30_000);   // in the second part
        service.Pause();
        var paused = await Until(service, s => s.Phase == RemodelPhase.Paused);
        int asked = _bench.Host.Requests.Count;
        await Task.Delay(200);
        Assert.Equal((paused.Done, asked), (service.Status.Done, _bench.Host.Requests.Count));
        service.Dispose();

        var again = _bench.Service();   // not even a look: what is on the disk is signed
        var still = await Until(again, s => s.Phase == RemodelPhase.Paused);
        Assert.Equal((RemodelPackKind.Standard, "1.0.0"), (still.Kind, still.Version));
        Assert.True(still.Done >= manifest.Parts[0].Size);
        Assert.Equal(asked, _bench.Host.Requests.Count);
        _bench.Host.SlowMilliseconds = 0;
        again.Resume();
        Assert.Equal("", (await Until(again, s => !s.Busy)).Problem);
        Same(pack, _bench.Restart(out _));
        Assert.Equal(1, _bench.Host.Count(manifest.Parts[0].Name));   // the first part was kept
        Assert.Contains(_bench.Host.Requests, r => r.Contains(manifest.Parts[1].Name) && r.Contains("Range:"));
    }

    [Fact]
    public async Task A_download_that_ran_when_the_game_ended_goes_on_at_the_next_start()
    {
        string pack = _bench.Pack("pack");
        _bench.Publish(pack);
        var service = await _bench.Looked();
        _bench.Host.SlowMilliseconds = 10;
        service.Start(RemodelPackKind.Standard);
        await Until(service, s => s.Done > 50_000);
        service.Dispose();
        _bench.Host.SlowMilliseconds = 0;
        var again = _bench.Service();
        Assert.Equal("1.0.0", (await Until(again, s => s.Installed is not null)).Installed!.Version);
        Same(pack, _bench.Restart(out _));
    }

    [Fact]
    public async Task It_waits_during_a_match_unless_the_player_says_go_on_and_each_match_asks_anew()
    {
        _bench.Publish(_bench.Pack("pack", files: 12));
        var service = await _bench.Looked();
        _bench.Host.SlowMilliseconds = 15;
        service.Start(RemodelPackKind.Standard);
        await Until(service, s => s.Done > 0);
        service.InMatch(true);
        await Until(service, s => s.Phase == RemodelPhase.PausedForMatch);
        service.Resume();
        await Until(service, s => s.Phase == RemodelPhase.Downloading);
        service.InMatch(false);
        service.InMatch(true);
        await Until(service, s => s.Phase == RemodelPhase.PausedForMatch);
        service.InMatch(false);
        _bench.Host.SlowMilliseconds = 0;
        Assert.Equal("", (await Until(service, s => !s.Busy)).Problem);
        Assert.NotNull(service.Status.Installed);
    }

    [Fact]
    public async Task A_wrong_checksum_is_tried_once_more_and_then_refused()
    {
        var manifest = _bench.Publish(_bench.Pack("pack"));
        var service = await _bench.Looked();
        string name = manifest.Parts[0].Name;
        byte[] good = _bench.Host.Files[name], bad = [.. good];
        bad[^1] ^= 1;
        _bench.Host.Files[name] = bad;
        var failed = await _bench.Install(service);
        Assert.Equal(RemodelPhase.Failed, failed.Phase);
        Assert.Contains("checksum is wrong", failed.Problem);
        Assert.Equal((2, null), (_bench.Host.Count(name), failed.Installed));
        Assert.Equal("", _bench.Store.Open().Folder ?? "");
        _bench.Host.Files[name] = good;
        service.Resume();
        await Until(service, s => s.Installed is not null);
    }

    [Fact]
    public async Task A_file_that_changed_between_two_tries_is_noticed_and_fetched_anew()
    {
        string pack = _bench.Pack("pack");
        var manifest = _bench.Publish(pack);
        var service = await _bench.Looked();
        string name = manifest.Parts[0].Name;
        byte[] good = _bench.Host.Files[name];
        byte[] older = [.. good.Select(b => (byte)~b)];
        _bench.Host.Files[name] = older;   // the first piece is of another file
        (_bench.Host.BreakAfter, _bench.Host.Breaks) = (60_000, 1);
        bool swapped = false;
        _bench.Host.Redirect = asked => { if (asked == name && _bench.Host.Count(name) == 2 && !swapped) { swapped = true; _bench.Host.Files[name] = good; } return null; };
        Assert.Equal("", (await _bench.Install(service)).Problem);
        Assert.Equal((true, 3), (swapped, _bench.Host.Count(name)));   // broke off, went on with the new file, then whole
        Same(pack, _bench.Restart(out _));
    }

    [Fact]
    public async Task A_new_version_that_takes_its_place_meanwhile_is_downloaded_instead()
    {
        var old = _bench.Publish(_bench.Pack("pack"));
        var service = await _bench.Looked();
        string next = _bench.Pack("next", seed: 2);
        _bench.Host.Redirect = name =>
        {
            if (name != old.Parts[1].Name) return null;   // before the second part is answered
            _bench.Host.Redirect = _ => null;
            _bench.Publish(next, version: "1.1.0");
            foreach (var part in old.Parts) _bench.Host.Files.TryRemove(part.Name, out _);
            return null;
        };
        Assert.Equal("1.1.0", (await _bench.Install(service)).Installed!.Version);
        Same(next, _bench.Restart(out _));
    }

    [Fact]
    public async Task A_missing_part_a_wrong_signature_and_a_strange_redirect_end_in_one_clear_line()
    {
        var manifest = _bench.Publish(_bench.Pack("pack"));
        var service = await _bench.Looked();
        _bench.Host.Files.TryRemove(manifest.Parts[1].Name, out _);
        Assert.Equal("A file of the pack is missing on the server.", (await _bench.Install(service)).Problem);
        service.Cancel();
        await Until(service, s => s.Phase == RemodelPhase.Idle);
        Assert.DoesNotContain("work", Left());

        _bench.Host.Redirect = name => name.Contains(".part") ? "http://example.org/part" : null;
        Assert.Contains("does not trust", (await _bench.Install(service)).Problem);
        service.Cancel();
        await Until(service, s => s.Phase == RemodelPhase.Idle);
        // On this same address a redirect is followed, but not in circles.
        _bench.Host.Redirect = name => name.EndsWith(".part01") ? "/" + name : null;
        Assert.Contains("in circles", (await _bench.Install(service)).Problem);
        service.Cancel();   // or the next service would go on with this download, and be busy
        await Until(service, s => s.Phase == RemodelPhase.Idle);

        string envelope = RemodelPackFormat.EnvelopeName(RemodelPackKind.Standard);
        _bench.Host.Files[envelope] = RemodelPackFormat.Sign(manifest, UpdateSignature.GenerateKeyPair().PrivatePem);
        var other = await _bench.Looked();
        Assert.Null(other.Status.Standard);
        other.Start(RemodelPackKind.Standard);
        Assert.False(other.Status.Busy);
    }

    [Fact]
    public async Task Too_little_room_is_said_before_the_start_and_a_disk_that_fills_up_leaves_the_old_state()
    {
        var manifest = _bench.Publish(_bench.Pack("pack"));
        _bench.Free = RemodelPackService.RoomFor(manifest) - 1;
        var service = await _bench.Looked();
        var refused = await _bench.Install(service);
        Assert.Matches("^Not enough room on the disk: .* needed, .* free\\.$", refused.Problem);
        Assert.Equal(0, _bench.Host.Count(manifest.Parts[0].Name));

        _bench.Free = long.MaxValue;
        // The real error of the system where it has a device for it.
        _bench.CreateFile = path => path.EndsWith("fig03.mdl") ? File.Exists("/dev/full") ? new FileStream("/dev/full", FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 0)
            : throw new IOException("full", unchecked((int)0x80070070)) : new FileStream(path, FileMode.Create);
        var full = await _bench.Looked();
        Assert.Equal("The disk is full. Make room, then try again.", (await _bench.Install(full)).Problem);
        Assert.Null(_bench.Store.Read());
        full.Dispose();
        _bench.CreateFile = null;
        await Until(_bench.Service(), s => s.Installed is not null);
    }

    [Fact]
    public async Task Cancel_deletes_what_came_and_leaves_the_installed_pack()
    {
        string pack = _bench.Pack("pack");
        _bench.Publish(pack);
        await _bench.Install(await _bench.Looked());
        string folder = _bench.Restart(out _);
        _bench.Publish(_bench.Pack("big", seed: 3), RemodelPackKind.Full);
        var service = await _bench.Looked(folder);
        _bench.Host.SlowMilliseconds = 20;
        service.Start(RemodelPackKind.Full);
        await Until(service, s => s.Done > 0);
        service.Cancel();
        Assert.Equal((RemodelPhase.Idle, ""), await Until(service, s => !s.Busy) is var end ? (end.Phase, end.Problem) : default);
        Assert.DoesNotContain("work", Left());
        Assert.False(service.Status.RestartNeeded);
        Assert.Equal(folder, _bench.Restart(out _));
        Same(pack, folder);
    }

    [Fact]
    public async Task The_full_pack_replaces_the_standard_one_and_back_and_the_old_one_goes_only_after_the_new_one_was_opened()
    {
        string small = _bench.Pack("small"), big = _bench.Pack("big", seed: 4, files: 9);
        _bench.Publish(small);
        _bench.Publish(big, RemodelPackKind.Full);
        await _bench.Install(await _bench.Looked());
        string first = _bench.Restart(out _);
        var service = await _bench.Looked(first);
        var done = await _bench.Install(service, RemodelPackKind.Full);
        Assert.True(done.RestartNeeded);
        Same(small, first);   // the game still reads from it
        string second = _bench.Restart(out _);
        Same(big, second);
        var tidy = await _bench.Looked(second);
        for (int i = 0; Directory.Exists(first) && i < 200; i++) await Task.Delay(10);
        Assert.False(Directory.Exists(first));
        await _bench.Install(tidy);
        string third = _bench.Restart(out _);
        Same(small, third);
        Assert.NotEqual(first, third);
    }

    [Fact]
    public async Task A_new_pack_that_is_damaged_or_cannot_be_opened_gives_way_to_the_one_before()
    {
        string small = _bench.Pack("small");
        _bench.Publish(small);
        _bench.Publish(_bench.Pack("big", seed: 4), RemodelPackKind.Full);
        await _bench.Install(await _bench.Looked());
        string first = _bench.Restart(out _);
        await _bench.Install(await _bench.Looked(first), RemodelPackKind.Full);
        foreach (var s in _bench.Services) s.Dispose();
        // Two starts that began to load it and never got to the end.
        Assert.NotEqual(first, _bench.Store.Open().Folder);
        Assert.NotEqual(first, _bench.Store.Open().Folder);
        var (folder, problem) = _bench.Store.Open();
        Assert.Equal(first, folder);
        Assert.Contains("could not be opened", problem);
        Assert.Equal(("standard", "1.0.0"), (_bench.Store.Read()!.Kind, _bench.Store.Read()!.Version));

        await _bench.Install(await _bench.Looked(first), RemodelPackKind.Full);
        File.Delete(Path.Combine(_bench.Store.FolderOf(_bench.Store.Read()!.Folder), "fig02.mdl"));
        Assert.Equal(first, _bench.Restart(out problem));
        Assert.Contains("fig02.mdl is missing or damaged", problem);
    }

    [Fact]
    public async Task A_damaged_pack_means_the_classic_look_one_line_and_a_repair()
    {
        string pack = _bench.Pack("pack");
        _bench.Publish(pack);
        await _bench.Install(await _bench.Looked());
        string folder = _bench.Restart(out _);
        using (var cut = File.OpenWrite(Path.Combine(folder, "fig01.mdl"))) cut.SetLength(10);
        Assert.Equal("", _bench.Restart(out string? problem));
        Assert.Equal("The remodel pack is damaged (fig01.mdl is missing or damaged). The classic look is shown.", problem);
        var service = _bench.Service(damage: problem!);
        service.Look();
        await Until(service, s => s.Look == RemodelLook.Published);
        Assert.False(service.Status.RestartNeeded);
        Assert.Equal(("", true), await _bench.Install(service) is var s ? (s.Damage, s.RestartNeeded) : default);
        Same(pack, _bench.Restart(out problem));
        Assert.Null(problem);
        foreach (string nonsense in new[] { "", "{", "[]", "{\"folder\":\"../../elsewhere\",\"kind\":\"full\",\"name\":\"x\",\"version\":\"1.0\"}" })
        {
            File.WriteAllText(Path.Combine(_bench.Root, "current.json"), nonsense);
            Assert.Equal((null, null), _bench.Store.Open());
            _bench.Store.CleanUp(null);
            Assert.Contains(Left(), n => n.StartsWith("standard-"));   // unreadable is not "nothing installed"
        }
    }

    [Fact]
    public async Task Remove_goes_back_to_classic_and_frees_the_disk_at_the_next_start()
    {
        _bench.Publish(_bench.Pack("pack"));
        await _bench.Install(await _bench.Looked());
        string folder = _bench.Restart(out _);
        var service = _bench.Service(folder);
        service.Remove();
        Assert.Equal((null, true), (service.Status.Installed, service.Status.RestartNeeded));
        await Task.Delay(100);
        Assert.True(Directory.Exists(folder));   // the game still reads from it
        Assert.Equal("", _bench.Restart(out string? problem));
        Assert.Null(problem);
        _bench.Service();
        for (int i = 0; Directory.Exists(folder) && i < 200; i++) await Task.Delay(10);
        Assert.Equal(["lock"], Left());
    }

    [Fact]
    public async Task A_newer_version_is_offered_and_an_older_one_is_not()
    {
        string pack = _bench.Pack("pack");
        _bench.Publish(pack, version: "1.2.0");
        await _bench.Install(await _bench.Looked());
        string folder = _bench.Restart(out _);
        Assert.Null((await _bench.Looked(folder)).Status.Newer);
        _bench.Publish(pack, version: "1.1.9");
        Assert.Null((await _bench.Looked(folder)).Status.Newer);
        _bench.Publish(pack, version: "1.10.0");
        Assert.Equal("1.10.0", (await _bench.Looked(folder)).Status.Newer!.Version);
    }

    [Fact]
    public async Task With_a_folder_of_the_players_own_nothing_is_asked_written_or_deleted()
    {
        _bench.Publish(_bench.Pack("pack"));
        await _bench.Install(await _bench.Looked());
        foreach (var s in _bench.Services) s.Dispose();
        string[] before = Left();
        int asked = _bench.Host.Requests.Count;
        // Even when the folder they named is the installed pack itself.
        var service = _bench.Service(_bench.Store.FolderOf(_bench.Store.Read()!.Folder), own: true);
        service.Look(); service.Start(RemodelPackKind.Standard); service.Remove(); service.Resume(); service.Cancel();
        await Task.Delay(100);
        Assert.Equal((RemodelPhase.Idle, true, asked), (service.Status.Phase, service.Status.OwnFolder, _bench.Host.Requests.Count));
        Assert.Equal(before, Left());
    }

    [Fact]
    public async Task Two_copies_of_the_game_do_not_write_into_the_same_folder()
    {
        _bench.Publish(_bench.Pack("pack"));
        var one = await _bench.Looked();
        var two = await _bench.Looked();
        _bench.Host.SlowMilliseconds = 20;
        one.Start(RemodelPackKind.Standard);
        await Until(one, s => s.Done > 0);
        Assert.Equal("Another copy of the game is installing a remodel pack.", (await _bench.Install(two)).Problem);
        two.Cancel();
        await Until(two, s => !s.Busy && s.Phase == RemodelPhase.Idle);
        _bench.Host.SlowMilliseconds = 0;
        Assert.Equal("", (await Until(one, s => !s.Busy)).Problem);
        Assert.NotNull(one.Status.Installed);
    }
}
