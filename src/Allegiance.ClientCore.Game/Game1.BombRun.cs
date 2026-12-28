using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.Tools.McpSpawner;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// BM1 — bomb runs in the player's game (port addition, no native counterpart). While the player commands a skirmish the game proposes a run on an
/// enemy base in a small popup: assign the suggested pilot, choose another, or not now; after ten seconds the suggestion is assigned. The order is
/// native's own, to one pilot. Whoever is asked to lead reads so here, in every game.
/// <para>The mission is read by <see cref="BombMissionBook"/> as the bot programs read it.</para>
/// </summary>
/// <remarks>The fields are made on first use, because tests build a <c>Game1</c> without its initialisers.</remarks>
public sealed partial class Game1
{
    internal const string BombRunAssignKey = "BombRunAssign", BombRunNextKey = "BombRunNext", BombRunNotNowKey = "BombRunNotNow";
    private static readonly string[] BombRunKeys = [BombRunAssignKey, BombRunNextKey, BombRunNotNowKey];

    private BombMissionBook? _bombBook;
    private BombRunPopup? _bombPopup;
    private HashSet<short>? _bombFailed;               // who was asked for this run and did not launch
    private (long Mission, short Side)? _bombBattle;
    private double _bombFrameAt, _bombBattleSince, _bombLookAt, _bombNotNowUntil;
    private long _bombChatsRead;
    private BombMission? _bombTold;                    // the mission whose state the player knows
    private BombMissionPhase _bombToldPhase;
    private short _bombOrdered = -1;                   // the leader of the run this player ordered
    private bool? _bombProposals;
    private string? _bombKeyDown;
    private KeyBinding? _bombChord;
    private bool _bombMouseDown, _bombMouseHeld;
    private Rectangle _bombBox;
    private List<(Rectangle Place, string? Key, short Ship)>? _bombButtons;
    private IReadOnlySet<short>? _bombDesks;

    private BombMissionBook BombBook => _bombBook ??= new();
    private BombRunPopup BombPopup => _bombPopup ??= new();
    private HashSet<short> BombFailed => _bombFailed ??= [];

    // ---- every frame ----

    /// <summary>In every state of the game and before anything returns early.</summary>
    private void UpdateBombRun(KeyboardState keys, MouseState mouse)
    {
        double step = Math.Clamp(_nowSeconds - _bombFrameAt, 0, 1);
        _bombFrameAt = _nowSeconds;
        if (_skirmish?.Paused == true) { _bombBattleSince += step; _bombPopup?.Hold(step); }   // the battle stands still, and so do both clocks
        FollowBombMission();
        if (!_proofEnabled && !IsActive) (keys, mouse) = (default, default);
        StepBombRunKeys(keys);
        StepBombRunMouse(mouse);
        if (WhyNoBombRun(truce: false) is not null) { if (_bombPopup is { IsOpen: true }) BombPopup.Close(); return; }
        if (_nowSeconds >= _bombLookAt)
        {
            _bombLookAt = _nowSeconds + 0.5;
            if (BombPopup.IsOpen) RefreshBombRun(); else ProposeBombRun();
        }
        if (BombPopup.TimeIsUp(_nowSeconds)) AssignBombRun("the time is up");
    }

    /// <summary>What the whole side is told about the mission, and what this player has to know of it.</summary>
    private void FollowBombMission()
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            (long, short)? battle = world.MySideId is >= 0 and var side && world.Mission?.Stage == MissionStageMessage.StageStarted && world.GameOverResult is null
                ? (world.MissionGeneration, side) : null;
            if (battle != _bombBattle)
            {
                _bombBattle = battle;
                (_bombBattleSince, _bombNotNowUntil, _bombLookAt) = (_nowSeconds, 0, 0);
                _bombChatsRead = world.Events.ChatSequence;
                _bombOrdered = -1;
                (_bombTold, _bombDesks) = (null, null);
                _bombBook?.Forget();
                _bombFailed?.Clear();
                _bombPopup?.Close();
            }
            if (battle is not { } here) return;
            long heard = world.Events.ChatSequence;
            if ((heard == _bombChatsRead && BombBook.Open is null) || world.MissionCore is not { } core) { _bombChatsRead = heard; TellAboutBombMission(world); return; }
            var news = world.Events.ChatsAfter(_bombChatsRead).ToArray();
            _bombChatsRead = heard;
            BombBook.Step(world, core, here.Item2, _nowSeconds, news);
            // The leader answers whoever asked, with native's own word for no (ClientWorld.RejectQueuedCommand).
            if (BombBook.Open is { Phase: BombMissionPhase.Ordered } asked && asked.Leader == _bombOrdered
                && news.Any(c => c.SidSender == asked.Leader && c.ChatTarget == (int)Allegiance.Core.Sim.ChatTarget.Individual && c.VoiceOver == NegativeVoice)) BombBook.Refused(_nowSeconds);
            TellAboutBombMission(world);
        }
    }
    private const short NegativeVoice = 1185;   // sounddef.mdl:465

    private void TellAboutBombMission(ClientWorld world)
    {
        if (BombBook.Mission is not { } mission) return;
        if (mission == _bombTold && mission.Phase == _bombToldPhase) return;
        bool before = mission == _bombTold;
        (_bombTold, _bombToldPhase) = (mission, mission.Phase);
        bool lead = mission.Leader == world.MyShipId;
        string place = world.Stations.TryGetValue(mission.Base, out var target) ? target.Name : "the enemy base";
        switch (mission.Phase)
        {
            case BombMissionPhase.Ordered when lead:
                world.PostSystemLine($"You are asked to lead the bomb run on {place}. Accept: {KeyOf("AcceptCommand").Label}, refuse: {KeyOf("RejectCommand").Label}.");
                break;
            case BombMissionPhase.Gathering when lead:
                world.PostSystemLine($"You lead the bomb run on {place}. Your team gathers outside.");
                break;
            case BombMissionPhase.Over:
                // The run is over for the whole side: a leader who still shows the order takes it off, so that the next one is seen as new.
                if (lead && before && mission.End is not (BombMissionEnd.Replaced or BombMissionEnd.GivenUp or BombMissionEnd.Refused)
                    && world.MyAcceptedCommand is { CommandId: OrderChange.CidAttack, TargetType: IgcObjectType.Station } mine && mine.TargetId == mission.Base)
                    _session.SendOrderChange(mission.Leader, OrderChange.CidNone, OrderChange.CmdAccepted, (IgcObjectType)(-1), -1);
                if (mission.Leader == _bombOrdered) EndOwnBombRun(world, mission);
                break;
        }
    }

    /// <summary>The run this player ordered is over. One that never launched is asked of the next pilot at once.</summary>
    private void EndOwnBombRun(ClientWorld world, BombMission mission)
    {
        _bombOrdered = -1;
        Console.WriteLine($"[bomb-run] the run led by {mission.Leader} ends: {mission.End}");
        if (mission.Launched) { BombFailed.Clear(); return; }
        if (mission.End is BombMissionEnd.Replaced or BombMissionEnd.BaseGone) return;
        BombFailed.Add(mission.Leader);
        string who = BombPilotName(world, mission.Leader);
        world.PostSystemLine(mission.End == BombMissionEnd.Refused ? $"{who} does not lead the bomb run." : $"{who} did not get out with a bomber.");
        _bombAskAgain = true;
    }
    private bool _bombAskAgain;

    // ---- the keys ----

    private void StepBombRunKeys(KeyboardState keys)
    {
        string? down = null;
        if (keys.GetPressedKeyCount() > 0)
            foreach (string action in BombRunKeys) if (KeyBindingStore.Instance.Map.IsDownMostSpecific(keys, action)) { down = action; break; }
        bool pressed = down is not null && down != _bombKeyDown;
        _bombKeyDown = down;
        if (!pressed || !(_state is ClientState.Flying) || _keyBindVisible && _keyBindController.Phase == KeyBindPhase.Capture) return;
        if (down != BombRunAssignKey && !BombPopup.IsOpen) return;      // closed, these two keys mean nothing here
        var chord = KeyOf(down!);
        if (_chatActive && (chord.Modifiers & (InputModifiers.Alt | InputModifiers.Control)) == 0) return;   // the key is a letter
        _bombChord = chord;
        BombRunAct(down!);
    }

    private KeyboardState WithoutBombRunKey(KeyboardState keys)
    {
        if (_bombChord is not { } chord) return keys;
        if (!keys.IsKeyDown(chord.Key)) { _bombChord = null; return keys; }
        return new KeyboardState(keys.GetPressedKeys().Where(k => k != chord.Key).ToArray());
    }

    private void BombRunAct(string action)
    {
        switch (action)
        {
            case BombRunAssignKey when BombPopup.IsOpen: AssignBombRun("the player"); break;
            case BombRunAssignKey: OpenBombRunByHand(); break;
            case BombRunNextKey: BombPopup.Next(_nowSeconds); break;
            case BombRunNotNowKey:
                BombPopup.Close();
                BombFailed.Clear();
                _bombAskAgain = false;
                _bombNotNowUntil = _nowSeconds + BombMissionBook.NotNowSeconds;
                Console.WriteLine("[bomb-run] not now");
                break;
        }
    }

    // ---- the mouse ----

    /// <summary>Only where the pointer is free already (hangar, map, menus); in flight the mouse steers.</summary>
    private void StepBombRunMouse(MouseState mouse)
    {
        bool down = mouse.LeftButton == ButtonState.Pressed, pressed = down && !_bombMouseDown;
        _bombMouseDown = down;
        if (!down) _bombMouseHeld = false;
        if (!pressed || _bombPopup is not { IsOpen: true } || !IsMouseVisible || !_bombBox.Contains(mouse.X, mouse.Y)) return;
        _bombMouseHeld = true;
        foreach (var (place, key, ship) in _bombButtons ?? [])
        {
            if (!place.Contains(mouse.X, mouse.Y)) continue;
            if (key is not null) BombRunAct(key); else BombPopup.Choose(ship, _nowSeconds);
            return;
        }
    }

    /// <summary>A click on the popup is not a click on what lies under it, also when the popup closes with it.</summary>
    private MouseState WithoutBombRunClick(MouseState mouse) => !_bombMouseHeld && !(_bombPopup is { IsOpen: true } && IsMouseVisible && _bombBox.Contains(mouse.X, mouse.Y)) ? mouse
        : new MouseState(mouse.X, mouse.Y, mouse.ScrollWheelValue, ButtonState.Released, mouse.MiddleButton, mouse.RightButton, mouse.XButton1, mouse.XButton2, mouse.HorizontalScrollWheelValue);

    // ---- the proposal ----

    /// <summary>Null when the player may order a bomb run here and now, else what to tell.</summary>
    /// <param name="truce">Also ask whether the bots may attack bases yet.</param>
    private string? WhyNoBombRun(bool truce)
    {
        if (_skirmish is not { HasBombRuns: true } battle || TrainingActive || Rewatching || _benchmark is not null || _state != ClientState.Flying)
            return "Bomb runs are ordered in a skirmish you started.";
        if (_bombBattle is null || _seatChange is not null || LocalSpectating || _session.Lost) return "Join a side first: you command the side you fly for.";
        lock (_session.Gate) if (!battle.PlayerCommands || !_session.World.IsTeamLeader) return $"The AI commands and orders the bomb runs. {KeyOf(AiCommanderKey).Label}: you command.";
        if (!truce) return null;
        double left = battle.TruceSeconds - (_nowSeconds - _bombBattleSince);
        return left > 0 ? $"Your pilots leave the enemy bases alone for another {Math.Ceiling(left / 60):F0} min." : null;
    }

    private (DataStationIGC Target, List<BombRunPilot> Pilots, BombPilot? Best)? LookForBombRun()
    {
        // The server is asked, because the game knows bots only by the names it shows; while it is busy the last answer counts.
        _bombDesks = _skirmish!.SeatsThatNeverFly(_bombBattle!.Value.Side) ?? _bombDesks;
        if (_bombDesks is not { } desks) return null;
        lock (_session.Gate)
        {
            var world = _session.World;
            short side = _bombBattle.Value.Side;
            if (world.MissionCore is not { } core || BombMissions.Target(world, core, side) is not { } target) return null;
            var all = BombMissions.Pilots(world, core, side, target, world.MyMoney ?? 0, s => desks.Contains(s.ShipId));
            // Persons first, then the bots that can lead, the best first.
            var shown = all.Where(p => p.Person || p.CanLead && !BombFailed.Contains(p.Ship)).OrderBy(p => p.Person ? 0 : 1).ThenBy(p => p.Person ? 0 : BombMissions.Rank(p) ?? 9).ThenBy(p => p.Ship)
                .Select(p => new BombRunPilot(p.Ship, BombPilotName(world, p.Ship), Doing(p.State), p.CanLead, p.Ship == world.MyShipId ? 0 : p.Lacks)).ToList();
            return (target, shown, BombMissions.Choose(all, BombFailed, persons: false) ?? BombMissions.Choose(all, BombFailed, persons: true));
        }
    }

    private static string BombPilotName(ClientWorld world, short ship) => ship == world.MyShipId ? "me"
        : world.Ships.TryGetValue(ship, out var s) && s.CharacterName is { Length: > 0 } name ? name : $"ship {ship}";

    private static string Doing(BombPilotState state) => state switch
    {
        BombPilotState.Docked => "docked", BombPilotState.DockedInBomber => "docked in a bomber", BombPilotState.FlyingBomber => "flying a bomber",
        BombPilotState.Fighting => "in a fight", BombPilotState.Pod => "in a pod", BombPilotState.Turret => "in a turret", _ => "flying",
    };

    private void ProposeBombRun()
    {
        if (!BombProposalsOn || _nowSeconds < _bombNotNowUntil || BombBook.Open is not null || !_bombAskAgain && !BombBook.MayBegin(_nowSeconds)
            || WhyNoBombRun(truce: true) is not null || LookForBombRun() is not { } found) return;
        if (found.Best is not { } best)
        {
            if (BombBook.MayBegin(_nowSeconds)) BombFailed.Clear();   // all have had their turn: after the pause they are asked again
            return;
        }
        _bombAskAgain = false;
        BombPopup.Open(found.Target.StationId, found.Target.Name, found.Pilots, best.Ship, _nowSeconds, byHand: false);
        _sound?.PlayPositiveClick();
        Console.WriteLine($"[bomb-run] proposed: base={found.Target.StationId} '{found.Target.Name}' leader={best.Ship} ({best.State}) of {found.Pilots.Count}");
    }

    private void OpenBombRunByHand()
    {
        string? no = WhyNoBombRun(truce: true);
        if (no is null && BombBook.Open is not null) no = "A bomb run is under way already.";
        var found = no is null ? LookForBombRun() : null;
        if (no is null && found is null) no = "Your side knows no enemy base it can reach.";
        if (no is null && found is { Best: null }) no = "No pilot can take a bomber now.";
        if (no is not null) { SayAboutAiPilot(no); _sound?.PlayError(); return; }
        _bombNotNowUntil = 0;
        BombPopup.Open(found!.Value.Target.StationId, found.Value.Target.Name, found.Value.Pilots, found.Value.Best!.Value.Ship, _nowSeconds, byHand: true);
        _sound?.PlayPositiveClick();
        Console.WriteLine($"[bomb-run] opened by hand: base={found.Value.Target.StationId}");
    }

    /// <summary>Pilots come and go while the popup is open. Another nearest base is another question.</summary>
    private void RefreshBombRun()
    {
        if (LookForBombRun() is not { } found || found.Target.StationId != BombPopup.Base) { BombPopup.Close(); return; }
        BombPopup.Refresh(found.Pilots, found.Best?.Ship);
    }

    private void AssignBombRun(string by)
    {
        RefreshBombRun();   // the marked pilot may have launched since the last look
        if (!BombPopup.IsOpen || BombPopup.MarkedPilot is not { CanLead: true } leader) return;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (!world.Ships.TryGetValue(leader.Ship, out var ship) || world.MySideId is not { } side) return;
            if (leader.Pays > 0) _session.SendPlayerDonation(new() { ShipID = leader.Ship, MoneyGiven = (int)leader.Pays });
            _bombOrdered = leader.Ship;
            BombMissionBook.Order(_session, side, leader.Ship, ship.CharacterName, BombPopup.Base, BombPopup.BaseName);
        }
        Console.WriteLine($"[bomb-run] ordered by {by}: base={BombPopup.Base} '{BombPopup.BaseName}' leader={leader.Ship} '{leader.Name}'");
        _sound?.PlayPositiveClick();
        BombPopup.Close();
    }

    // ---- the option ----

    private bool BombProposalsOn => _bombProposals ??= IntroPreferences.Load().BombRunProposals;

    private void ToggleBombProposals()
    {
        bool on = !BombProposalsOn;
        _bombProposals = on;
        var saved = IntroPreferences.Load();
        saved.BombRunProposals = on;
        saved.Save();
        if (!on && BombPopup is { IsOpen: true, ByHand: false }) BombPopup.Close();
        Console.WriteLine($"[bomb-run] proposals -> {(on ? "on" : "off")} (saved)");
    }

    // ---- the picture ----

    /// <summary>Under the lines of the AI pilot and the AI commander, at the left edge: clear of the chat, the middle of the screen and the target. Larger on a large screen.</summary>
    private void DrawBombRunPopup()
    {
        _bombBox = Rectangle.Empty;
        var buttons = _bombButtons ??= [];
        buttons.Clear();
        if (_bombPopup is not { IsOpen: true } popup || _state != ClientState.Flying || _hudHidden || _frame.Result is not null) return;
        bool modern = ActiveHud.Id == HudSkinIds.Modern;
        var ink = modern ? new Color(120, 220, 255) : PortLineInk;
        var plain = modern ? Color.White : HudInk.Classic ? Color.White : new Color(255, 236, 190);
        var vp = GraphicsDevice.Viewport;
        float scale = 0.8f * Math.Clamp(vp.Height / 1080f, 1f, 2f);
        int line = (int)MathF.Ceiling(_hudSmall.LineSpacing * scale) + 4, pad = (int)(10 * scale);
        string title = popup.Title(_nowSeconds);
        int first = popup.FirstRow;
        var rows = popup.Pilots.Skip(first).Take(BombRunPopup.VisibleRows).ToArray();
        int more = popup.Pilots.Count - rows.Length;
        string assign = popup.AssignText(KeyOf(BombRunAssignKey).Label), next = BombRunPopup.NextText(KeyOf(BombRunNextKey).Label), later = BombRunPopup.NotNowText(KeyOf(BombRunNotNowKey).Label);
        int Wide(string text) => (int)MathF.Ceiling(_hudSmall.MeasureString(HudFormat.Printable(text)).X * scale);
        int mark = (int)(14 * scale);
        int width = new[] { Wide(title), Wide(assign), Wide(next) + Wide(later) + 3 * pad }.Concat(rows.Select(r => Wide(BombRunPopup.Row(r)) + mark)).Max() + 2 * pad;
        width = Math.Max(width, (int)(300 * scale));   // steady while names change
        int height = line * (rows.Length + (more > 0 ? 4 : 3)) + 2 * pad;
        var lines = OwnTextLines;
        _bombBox = new Rectangle(12, Math.Max(150, lines.IsEmpty ? 0 : lines.Bottom + 6), width, height);

        void Write(string text, int x, int y, Color colour) => _spriteBatch.DrawString(_hudSmall, HudFormat.Printable(text), new Vector2(x, y + 2), colour, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _spriteBatch.Draw(_whitePixel, _bombBox, PortLinePlate(new Color(8, 12, 18, 225)));
        _spriteBatch.Draw(_whitePixel, new Rectangle(_bombBox.X, _bombBox.Y, width, 2), ink);
        if (popup.Left(_nowSeconds) is not null)   // the time as a bar as well: seen without reading
            _spriteBatch.Draw(_whitePixel, new Rectangle(_bombBox.X, _bombBox.Bottom - 3, (int)(width * popup.Share(_nowSeconds)), 3), ink);
        int left = _bombBox.X + pad, top = _bombBox.Y + pad;
        Write(title, left, top, ink);
        top += line;
        foreach (var row in rows)
        {
            var place = new Rectangle(_bombBox.X, top, width, line);
            if (row.Ship == popup.Marked) { _spriteBatch.Draw(_whitePixel, place, ink * 0.25f); _spriteBatch.Draw(_whitePixel, new Rectangle(left, top + line / 2 - mark / 4, mark / 2, mark / 2), ink); }
            Write(BombRunPopup.Row(row), left + mark, top, row.CanLead ? plain : Color.Gray);
            if (row.CanLead) buttons.Add((place, null, row.Ship));
            top += line;
        }
        if (more > 0) { Write($"and {more} more", left + mark, top, Color.Gray); top += line; }
        Button(assign, left, top, BombRunAssignKey);
        top += line;
        Button(later, Button(next, left, top, BombRunNextKey) + 2 * pad, top, BombRunNotNowKey);
        _spriteBatch.End();

        int Button(string text, int x, int y, string key)
        {
            int wide = Wide(text);
            Write(text, x, y, ink);
            buttons.Add((new Rectangle(x - 4, y, wide + 8, line), key, -1));
            return x + wide;
        }
    }
}
