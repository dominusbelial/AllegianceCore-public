using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Audio;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>CS1 — what the pilots of a side hear when one of its drones is lost (<c>clintlib/appmsg.cpp:2857-2897</c>): the miner's
/// and the carrier's own voice, and for a constructor the <c>ConstructorDestroyedSound</c> of the station type it was to build.
/// Every other drone has only the error beep: <c>towerLayerDestroyedSound</c> and <c>minefieldLayerDestroyedSound</c> are both
/// <c>errorSound</c> in the artwork (<c>sounddef.mdl:744-745</c>), and native gives a combat drone the same.</summary>
public static class DroneLostSoundMap
{
    public const short MinerDestroyed = 1333, CarrierDestroyed = 1334;   // Igc/sounds.h through sounddef.mdl:742-743

    /// <summary>The voice, or null with <paramref name="beep"/> for the error beep; both empty when nothing is known to play.</summary>
    public static NativeVoiceCue? Resolve(in ClientSoundEvent ev, IReadOnlyDictionary<short, DataStationTypeIGC>? stationTypes, out bool beep)
    {
        beep = ev.Kind == ClientSoundEventKind.DroneLost;
        return ev.Kind switch
        {
            ClientSoundEventKind.MinerLost => NativeVoiceCatalog.Sounds.GetValueOrDefault(MinerDestroyed),
            ClientSoundEventKind.CarrierLost => NativeVoiceCatalog.Sounds.GetValueOrDefault(CarrierDestroyed),
            ClientSoundEventKind.ConstructorLost => Builds(ev.Name, stationTypes) is { } type
                ? NativeVoiceCatalog.Sounds.GetValueOrDefault(type.ConstructorDestroyedSound) : null,
            _ => null,
        };
    }

    /// <summary>Which station type a constructor was to build. Its PLAYERINFO does not say, but its name does: the server makes it
    /// of the type's builder name and the ship's number, as native does (<c>FedSrv.CPP:2252-2255</c>).</summary>
    /// <remarks>In some old cores two types share a builder name; the one the lower id has is taken.</remarks>
    public static DataStationTypeIGC? Builds(string? droneName, IReadOnlyDictionary<short, DataStationTypeIGC>? stationTypes)
    {
        if (string.IsNullOrEmpty(droneName) || stationTypes is null) return null;
        var name = droneName.AsSpan().TrimEnd("0123456789").TrimEnd();
        DataStationTypeIGC? found = null;
        foreach (var type in stationTypes.Values)
            if (type.BuilderName is { Length: > 0 } builder && (found is null || type.StationTypeId < found.Value.StationTypeId)
                && name.Equals(builder.AsSpan().TrimEnd("0123456789").TrimEnd(), StringComparison.OrdinalIgnoreCase))
                found = type;
        return found;
    }
}
