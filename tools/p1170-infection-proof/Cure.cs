// P1189 — the cure in the real game (--cure). The server runs the crystal core with its own two Lances: conversion, cure and
// the way home are the server's; only the hits on the pilot are put in by hand. For the beams, two more clients' ships
// stand ahead of the pilot and fire real rounds across the view: a hive ship its Lance, a human ship the Cure Lance.
using System.Collections;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Srv = Allegiance.Server.Server;

static class CureScenes
{
    public const short Lance = 1010, CureLance = 1011;
    /// <summary>Runs on the server's thread before each of its ticks.</summary>
    public static volatile Action? EveryTick;

    /// <summary>One more pilot on each side: no side is ever empty, and each fires one of the two beams.</summary>
    public static ConnectionSession[] EnterOthers(Srv server, StaticCore core) =>
        [Enter(server, core, "Mate", 0), Enter(server, core, "Hive one", 1)];

    public static Ship? Ship(Srv server, string name) =>
        server.Missions[0].Sectors.SelectMany(s => s.Models.OfType<Ship>()).FirstOrDefault(s => s.Name == name);

    private static ConnectionSession Enter(Srv server, StaticCore core, string name, short side)
    {
        var client = new ConnectionSession();
        client.World.MissionCoreResolver = _ => core;
        client.InstalledTerms = needs => new() { Rulesets = KnownRulesets.All, Content = needs.Content };
        client.Connect(server.BoundPort, name);
        client.SendLogonRequest(new LogonRequest { CharacterName = name, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1,
            DwCookie = uint.MaxValue, SteamAuthTicket = new byte[16] });
        void Wait(Func<bool> done)
        {
            for (int i = 0; i < 5000 && !done(); i++) { server.TickSim(); Thread.Sleep(1); }
            if (!done()) throw new TimeoutException($"{name} did not get in: {client.Ack?.CharNameOrFailureReason}");
        }
        Wait(() => client.Ack is not null);
        client.SendPositionReq(side);
        Wait(() => client.World.MyShipId is not null && Ship(server, name) is not null);
        return client;
    }
}

sealed partial class InfectionScenes
{
    private Ship Other(string name) => CureScenes.Ship(server, name)!;

    private IEnumerator CureScript()
    {
        Get<VisualOptions>("_visuals").SetToggle(VisualFlags.CrystalLanceKey, true);
        Call("DismissBriefing");
        while (!Get<bool>("_dockedActive") || !Get<bool>("_nativeHangarScreen")) yield return null;
        foreach (var step in Launch()) yield return step;
        foreach (var step in Beams()) yield return step;

        Hit(0.6f, CureScenes.CureLance, 1);
        for (int i = 0; i < 30; i++) yield return null;
        Check(Percent == 0 && Gauge.IsEmpty, "a Cure Lance does nothing to a pilot who is not converted");
        onServer.Enqueue(() => Mine().SetFraction(1f));

        Hit(0.6f, CureScenes.Lance, 1);
        foreach (var step in Until(() => World(w => w.MySideId) == 1 && Notice == InfectionState.HiveNotice, "converted")) yield return step;
        foreach (var step in Until(() => Get<bool>("_nativeHangarScreen"), "in the hive's hangar")) yield return step;
        foreach (var step in Launch()) yield return step;

        Check(!Get<bool>("_autoPilotEngaged"), "the first launch from the hive does not fly itself home");
        foreach (var step in Until(() => Notice is null && Get<List<(string Text, double SetAt)>>("_criticalTips").Count == 0, "the conversion's lines leave", 15)) yield return step;
        Hit(0.15f, CureScenes.CureLance, 0);
        foreach (var step in Until(() => Percent is > 20 and < 50 && World(w => w.Infection.Cure), "a first Cure Lance hit reads below half")) yield return step;
        foreach (var step in Pictures("cure-rising", true)) yield return step;
        Hit(0.14f, CureScenes.CureLance, 0);
        foreach (var step in Until(() => Percent is >= 50 and < 80, "a second one past half")) yield return step;
        yield return null;
        Check(string.Join('|', Tips) == InfectionState.CureHoldingWarning, $"the first warning: {string.Join('|', Tips)}");
        foreach (var step in Pictures("cure-holding", true)) yield return step;
        Hit(0.14f, CureScenes.CureLance, 0);
        foreach (var step in Until(() => Percent is >= 80 and < 100, "a third one critical")) yield return step;
        yield return null;
        Check(string.Join('|', Tips) == InfectionState.CureCriticalWarning, $"one warning: {string.Join('|', Tips)}");
        foreach (var step in Pictures("cure-critical", true)) yield return step;

        onServer.Enqueue(Dock);
        foreach (var step in Until(() => Notice == InfectionState.CureStoppedNotice, "docking at the hive says stopped")) yield return step;
        foreach (var step in Until(() => Get<bool>("_nativeHangarScreen"), "in the hangar again")) yield return step;
        foreach (var step in Launch()) yield return step;
        Check(Gauge.IsEmpty, "after the dock: no gauge");

        Hit(0.6f, CureScenes.CureLance, 0);
        foreach (var step in Until(() => World(w => w.MySideId) == 0 && Notice == InfectionState.HomeNotice, "cured and home")) yield return step;
        foreach (var step in Until(() => Get<bool>("_nativeHangarScreen"), "in the hangar at home")) yield return step;
        foreach (var step in Banner("home")) yield return step;
        Check(World(w => w.Events.Chats.Any(c => c.Message == "P1170 pilot was cured and is back home with Humans.")), "the chat line");
        foreach (var step in Launch()) yield return step;
        Check(!Get<bool>("_autoPilotEngaged"), "nor does the first launch back at home");
        Hit(0.6f, CureScenes.Lance, 1);
        foreach (var step in Until(() => World(w => w.MySideId) == 1, "converted a second time")) yield return step;
    }

    private IEnumerable Beams()
    {
        var core = server.Missions[0].Core;
        onServer.Enqueue(() =>
        {
            var pilot = Mine();
            foreach (var (name, part) in new[] { ("Hive one", CureScenes.Lance), ("Mate", CureScenes.CureLance) })
            {
                var ship = Other(name);
                ship.ChangeHull(core.HullTypes[1500]);
                ship.StationId = null;
                ship.SetFraction(1f);
                server.Missions[0].PlaceShip(ship, pilot.Sector!);
                for (byte mount = 0; mount < 2; mount++) ship.MountPart(core.PartTypes[part], 0, mount, 255);
            }
            CureScenes.EveryTick = () =>
            {
                var o = pilot.Orientation;
                int row = 1;
                foreach (string name in new[] { "Hive one", "Mate" })
                {
                    var ship = Other(name);
                    ship.Position = pilot.Position + o.GetForward() * 220f - o.GetRight() * 130f + o.GetUp() * (30f * row);
                    ship.Velocity = pilot.Velocity;
                    ship.Orientation.Set(o.GetRight(), o.GetUp());
                    ship.Energy = ship.EffectiveMaxEnergy();
                    ship.StateM |= ShipControlState.AllWeapons;
                    row = -1;
                }
            };
        });
        var beams = Get<FlightEffectPools>("_flightEffects").CrystalLance;
        bool Both() => beams.Beams.Any(b => CrystalLanceBeams.IsBlue(b.Color)) && beams.Beams.Any(b => !CrystalLanceBeams.IsBlue(b.Color));
        foreach (string style in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
        {
            Style(style);
            foreach (var size in sizes)
            {
                Resize(size);
                for (int i = 0; i < 8; i++) yield return null;
                foreach (var step in Until(() => Both() && beams.Beams.All(b => Vector3.Distance(b.Head, b.Tail) > 150f), $"both beams, {style} {size.X}x{size.Y}")) yield return step;
                Console.WriteLine($"BEAMS {string.Join(' ', beams.Beams.Select(b => b.Color).Distinct())}");
                _shot = $"beams-{style}-{size.X}x{size.Y}";
                yield return null;
            }
        }
        onServer.Enqueue(() =>
        {
            CureScenes.EveryTick = null;
            foreach (string name in new[] { "Hive one", "Mate" })
            {
                var ship = Other(name);
                ship.StateM &= ~ShipControlState.WeaponsMask;
                ship.Position += ship.Orientation.GetUp() * 3000f;
            }
        });
    }
}
