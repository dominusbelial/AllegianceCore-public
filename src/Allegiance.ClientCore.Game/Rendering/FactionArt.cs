using System;
using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FA1 — the faction's own picture behind the loadout and the team lobby (<c>visuals.factionArt.look</c>), in the order of
/// its choices.</summary>
public enum FactionArtLook
{
    /// <summary>The port's dark screens, without a picture.</summary>
    Off,
    /// <summary>Native's pictures in native's proportions, still.</summary>
    Classic,
    /// <summary>A — the faction's emblem, dim, on the lobby's metal wall; a slow drift.</summary>
    Wall,
    /// <summary>B — the emblem large and lit in the team's colour, with a slow light passing over it.</summary>
    Banner,
}

/// <summary>FA1 — which picture belongs to which team. Native builds the names from the civilization's icon name in lower case: the
/// loadout shows <c>beltersloadoutpanebmp</c> (<c>WinTrek/load.cpp:845-858</c>), the team lobby <c>belterslobbybmp</c>
/// (<c>WinTrek/teamscreen.cpp:2479-2491</c>). The names of the cores' other factions, for the artwork list: bios, crimson, dn_faphbk,
/// effix, faohbk, gataaran, ictrainer, ironleague, lizards, p1_lobbybmp, p1_loadoutpanebmp, rixian, ta_draclobbybmp,
/// ta_dracloadoutpanebmp, technoflux, weed_valklobbybmp, weed_valkloadoutpanebmp; all in lower case.</summary>
public static class FactionArt
{
    /// <summary>Native's lobby picture where no faction's is shown: the same metal wall without an emblem.</summary>
    public const string DefaultPicture = "defaultwatermarkbmp";

    /// <summary>The icon name that stands for <see cref="DefaultPicture"/>.</summary>
    public const string NoFaction = "";

    public static FactionArtLook Of(VisualOptions? options)
        => (FactionArtLook)(options?.Choice(VisualFlags.FactionArtLookKey) ?? VisualFlags.Find(VisualFlags.FactionArtLookKey)?.DefaultChoiceIndex ?? 0);

    public static string LobbyPicture(string icon) => icon.Length == 0 ? DefaultPicture : icon.ToLowerInvariant() + "lobbybmp";

    /// <summary>Null without a side: native then asks for "loadoutpanemp" (<c>WinTrek/load.cpp:855</c>), a file that does not exist.</summary>
    public static string? LoadoutPicture(string icon) => icon.Length == 0 ? null : icon.ToLowerInvariant() + "loadoutpanebmp";

    /// <summary>The icon name of a side's civilization, or <see cref="NoFaction"/>. The loadout uses it as it is: native asks neither for
    /// ships nor for a random choice there.</summary>
    public static string IconOf(ClientWorld world, short side)
    {
        short civ;
        if (world.SideCivilizations.TryGetValue(side, out var chosen)) civ = chosen.CivId;
        else if (Record(world, side) is { } record) civ = record.CivId;
        else return NoFaction;
        return world.MissionCore is { } core && core.Civilizations.TryGetValue(civ, out var data) && !string.IsNullOrWhiteSpace(data.IconName)
            ? data.IconName : NoFaction;
    }

    /// <summary>The faction the lobby shows for the selected side: none for the team lobby itself, for a side without ships and for a
    /// random faction (<c>WinTrek/teamscreen.cpp:2484</c>).</summary>
    public static string LobbyIcon(ClientWorld world, short side)
    {
        if (side < 0 || !HasShips(world, side)) return NoFaction;
        if (world.SideCivilizations.TryGetValue(side, out var chosen) && chosen.Random) return NoFaction;
        return IconOf(world, side);
    }

    /// <summary>The team whose row is marked on the team screen, in the order of <see cref="SideSelectLayout.SelectableSideIds"/>; the
    /// team lobby when no team can be chosen.</summary>
    public static short MarkedSide(ClientWorld world, int index)
    {
        if (world.SideRoster is not { } roster) return ClientWorld.SideTeamLobby;
        int count = 0;
        foreach (var side in roster.Sides) if (world.IsSideActive(side.SideId)) count++;
        if (count == 0) return ClientWorld.SideTeamLobby;
        int at = Math.Max(index, 0) % count;
        foreach (var side in roster.Sides) if (world.IsSideActive(side.SideId) && at-- == 0) return side.SideId;
        return ClientWorld.SideTeamLobby;
    }

    private static bool HasShips(ClientWorld world, short side)
    {
        if (world.Ships.Count == 0) return Record(world, side) is { PlayerCount: > 0 };   // no player list yet, only the roster's count
        foreach (var ship in world.Ships.Values)
            if (ship.SideId == side && (ship.HasRealIdentity || ship.Player is not null)) return true;
        return false;
    }

    private static Allegiance.Core.Wire.SideRoster.SideRecord? Record(ClientWorld world, short side)
    {
        if (world.SideRoster is { } roster)
            foreach (var record in roster.Sides)
                if (record.SideId == side) return record;
        return null;
    }
}
