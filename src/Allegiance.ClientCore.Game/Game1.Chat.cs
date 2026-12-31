using System.Text;
using Microsoft.Xna.Framework;
using Allegiance.ClientCore.MonoGame.Chat;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    // Chat (P214): a text-input line composed from Window.TextInput characters
    // and sent via ConnectionSession.SendChat; a log overlay drawn from the
    // already-populated ClientWorld.Events.Chats. P456: the compose recipient
    // (_chatTarget) defaults to Team and persists across compose sessions
    // (native's m_chsChat is a member, console.cpp:644), so it lives here beside
    // the buffer, never reset when the input line closes.
    /// <summary>P805 — native ShowChatHistoryHUD toggle (menu-only,
    /// not persisted: WinTrek.cpp:2897,5074-5078,3934), default on.</summary>
    private bool _chatHistoryVisible = true;
    private void ToggleChatHistory() => _chatHistoryVisible = !_chatHistoryVisible;
    private bool _chatActive;
    private readonly StringBuilder _chatBuffer = new();
    // P818 — native keeps the compose recipient AND its ship list in one
    // ChatSubject member, m_chsChat(CHAT_TEAM) (console.cpp:537,644), which
    // survives QuitComposing. ChatSubjects is the port of that struct; _chatTarget
    // stays the recipient view of it so every existing reader is unchanged.
    private readonly ChatSubjects _chatRecipient = new();
    private ChatTarget _chatTarget => _chatRecipient.Target;
    // P787b — the compose's sector recipient override (SIM-0332): native's
    // console PickCluster starts a chat compose whose recipient is
    // CHAT_FRIENDLY_SECTOR addressed to the RIGHT-CLICKED cluster
    // (console.cpp:1743-1751, SetRecipient(CHAT_FRIENDLY_SECTOR, clusterID,
    // pcluster)); the compose state (m_chsChat) is a member, so the recipient
    // persists across compose sessions exactly like _chatTarget does. Null
    // until the first sector right-click; BaseClient::SendChat's NA →
    // GetChatCluster() fallback (clintlib.cpp:2352-2366: the viewed cluster,
    // else the ship's own) keeps applying while null.
    private short? _chatSectorRecipient = null;
    // P784 — the live compose state (native m_csComposeState,
    // console.cpp:524-529). _chatActive now means "a keyboard composer owns
    // typing" (Chat or Shell); Command/MouseCommand are mouse-driven compose
    // states that live only here. Quick stays derived from _qcMenuOpen.
    private NativeComposeState _composeState = NativeComposeState.NotComposing;
    private const int MaxChatLen = 880;
    // P757 — the chat pane's history view: native ChatListPaneImpl's channel
    // filter + autoscroll rules (chatpane.cpp), replacing the bare P626
    // offset. The rendered window still reads the model's Offset (lines pulled
    // from the newest edge; 0 = live edge).
    private readonly Rendering.ChatPaneModel _chatPane = new();
    // P806 — the native chat filter is TWO independent mechanisms, and the port
    // now drives both the native way (no cycle):
    //  * m_bPlayerChatsOnly (chatpane.cpp:146,228-233), the Game Options
    //    "Filter/Chats" switch: drops non-critical (non-player) chatter. Seeded
    //    from the persisted preference; the ChatPaneFilter key toggles it.
    //  * the LOBBY chat pane's channel list, which native sets from the chat
    //    target buttons [target, Individual, IndividualNoFilter, Admin]
    //    (teamscreen.cpp:3085-3118) and which the in-flight console pane leaves
    //    EMPTY (console.cpp:3439-3442). The port applies the lobby set on the
    //    ReadyCheck (team lobby) screen and clears it on the way into flight.
    private bool _chatPlayerChatsOnly;
    // P806 — native m_bFilterChatsToAll (WinTrek.cpp:3271, default true): drop
    // CHAT_EVERYONE lines while in game (trekigc.cpp:4493). Seeded from the
    // persisted Game Options value.
    private bool _chatFilterChatsToAll = true;
    private bool _chatPaneFilterWasDown;
    private bool _chatPaneFilterSeeded;
    // P806 — the team lobby's chat target (native m_chattargetChannel, default
    // Everyone on first open: teamscreen.cpp:1384-1390 restores the last tab,
    // 0 = Everyone) and the Tab edge latch for its three-button cycle.
    private ChatTarget _lobbyChatTarget = ChatTarget.Everyone;
    private bool _chatPgUpWasDown, _chatPgDnWasDown, _chatMsgUpWasDown, _chatMsgDnWasDown;
    private int _lastChatCount;
    private QuickChatDatabase? _quickChatDb;
    private bool _qcMenuOpen;
    private QuickChatMenu? _qcMenuNode;
    private List<QuickChatMenu> _qcMenuPath = new();
    private readonly HashSet<Keys> _qcKeysPrev = new();  // last-frame nav keys (rising-edge detection)
    private bool _qcRWasDown;                            // edge-detect the R open toggle

    private Dictionary<DirectoryChatLine, string>? _chatDirectoryFormats;
    private List<DirectoryChatLine>? _chatDirectoryScratch;
    private IReadOnlyList<DirectoryChatLine> CaptureDirectoryChatLines()
    {
        var scratch = _chatDirectoryScratch ??= [];
        _directoryChat?.CopyLinesTo(scratch);
        return scratch;
    }
    private readonly ModerationModel _moderation = new();

    private void SendChatLine()
    {
        string text = _chatBuffer.ToString().Trim();
        // P784 — every send ends in native QuitComposing (console.cpp:1618-1620):
        // the state resets and the typed text clears with it.
        SetComposeState(NativeComposeState.NotComposing);
        if (text.Length == 0)
            return;
        lock (_session.Gate)
        {
            if (_moderation.Handle(text, _session.World, out var boot))
            {
                if (boot is { } id) _session.SendQuitMission(id, QuitSideReason.LeaderBooted);
                return;
            }
        }
        // P871 — the HTTP lobby's directory channel (native's lobby-session chat
        // relay); "/lobby <text>" posts there instead of the game channel.
        if (text.StartsWith("/lobby ", StringComparison.OrdinalIgnoreCase))
        {
            SendDirectoryChat(text[7..].Trim());
            return;
        }
#if !SMALLGAME
        if (TakeCommandWithoutVote(text)) return;   // AC1
#endif
        Console.WriteLine($"[monogame] chat ({_chatTarget}) >> {text}");
        // P456: send to the compose's current target, not a hardcoded Everyone —
        // the recipient is client state (_chatTarget) so Tab cycling works and
        // the target persists across compose sessions. commandId=c_cidNone marks
        // a typed chat as carrying no order (P457), so the server never queues
        // one from it.
        // P784 — native BaseClient::SendChat converts a NA recipient to the
        // sender's own ids (clintlib.cpp:2312-2367): Individual → own ship id,
        // Wing → own wing id, Team → own side id, FriendlySector/AllSector →
        // the current chat cluster. The port's server routes Individual on
        // OidRecipient (ship id), Wing on the wing id and FriendlySector on the
        // sector id, so the compose fills all three from the world.
        var plan = CurrentChatSendPlan();
        // P818 — the send loop (native console.cpp:1448-1507): a Group recipient
        // goes out as ONE message per subject (first CHAT_GROUP, the rest
        // CHAT_GROUP_NOECHO — the server rewrites each to CHAT_INDIVIDUAL on its
        // oidRecipient, FedSrv.CPP:3531-3536); an Individual to yourself is never
        // put on the wire (clintlib.cpp:2422-2426). The sender's chat history
        // gains exactly one copy: the server's relay when the line is addressed
        // to the player's own ship, otherwise the local echo that native's
        // ReceiveChat performs for every send except CHAT_GROUP_NOECHO.
        foreach (var send in plan)
        {
            if (!send.LocalOnly)
                _session.SendChat(text, send.Target, oidRecipient: send.OidRecipient,
                    commandId: OrderChange.CidNone);
            if (send.EchoLocally)
                lock (_session.Gate)
                    _session.World.PostOwnChatLine(text, send.Target, send.OidRecipient);
            // ReceiveChat (or PostOwnChatLine for a private/local-only echo)
            // owns the training recipient latch. Do not record this send twice.
        }
    }

    // Native typed and sonic chats share SendChatInternal's current subject
    // plan (console.cpp:1448-1507,1592-1596).
    private IReadOnlyList<Rendering.ChatSendPlan.Send> CurrentChatSendPlan()
    {
        short oidRecipient = 0;
        short selfId = -1;
        IReadOnlyList<Rendering.ChatSendPlan.Send> plan = [];
        lock (_session.Gate)
        {
            var world = _session.World;
            // P818 — native SendChatInternal revalidates the subject list before
            // it sends (m_pchsCurrent->Reset(), console.cpp:1453): a group member
            // that left the mission drops out and a one-ship group becomes an
            // individual.
            ResetChatSubjectBeforeSend(world);
            short me = world.MyShipId ?? -1;
            selfId = me;
            Allegiance.ClientCore.State.ShipEntity? ownShip = null;
            if (me >= 0) world.Ships.TryGetValue(me, out ownShip);
            switch (_chatTarget)
            {
                case ChatTarget.Individual:
                    // P818 — the picked ship (native m_oidRecipient,
                    // console.cpp:300-302), the player's own only when the "Me"
                    // column (or a self pick) chose it.
                    oidRecipient = _chatRecipient.IndividualShipId ?? (me >= 0 ? me : (short)0);
                    break;
                case ChatTarget.Wing: if (ownShip is { } wingOwn) oidRecipient = wingOwn.WingId; break;
                case ChatTarget.Team: if (ownShip is { } sideOwn) oidRecipient = sideOwn.SideId; break;
                case ChatTarget.FriendlySector:
                case ChatTarget.AllSector:
                    // P787b — SIM-0332: the compose's sector recipient is the
                    // last RIGHT-CLICK-picked cluster when set (native
                    // console.cpp:1745-1746 SetRecipient), else the chat
                    // cluster fallback (native converts NA → GetChatCluster(),
                    // clintlib.cpp:2352-2366: the viewed cluster, else the own).
                    oidRecipient = _chatSectorRecipient
                        ?? world.ViewedClusterId
                        ?? (ownShip is { } sectorOwn ? sectorOwn.SectorId : (short)0);
                    break;
            }
            // The wire plan is native's send loop, built with or without an own
            // ship: a group recipient still fans out per subject, and an
            // Individual still addresses the picked ship (a bare transport with
            // no world simply resolves nothing, like the pre-P818 send).
            plan = Rendering.ChatSendPlan.Plan(_chatTarget, _chatRecipient.Ships, oidRecipient, selfId);
        }
        // No ship list and no individual (a world still settling): one chat for
        // the channel target, exactly as before P818.
        if (plan.Count == 0)
            plan = [new Rendering.ChatSendPlan.Send(_chatTarget, oidRecipient, LocalOnly: false, EchoLocally: false)];
        return plan;
    }

    private sealed class ChatWindow
    {
        internal readonly record struct Row(string Sender, string Text, ChatTarget Target, HudColor? Color, bool Leader);
        internal readonly List<Row?> Messages = [];
        internal readonly List<string> DirectoryLines = [];
        internal bool ShowSystem;
        private readonly List<string> _lines = [];
        private readonly List<HudColor?> _colors = [];
        private readonly List<bool> _leaders = [];
        private readonly Dictionary<Row, string> _formatted = [];
        private readonly Dictionary<short, string> _unknownSenders = [];
        internal string UnknownSender(short id)
        {
            if (_unknownSenders.TryGetValue(id, out var name)) return name;
            if (_unknownSenders.Count >= EventLog.Bound * 2) _unknownSenders.Clear();
            return _unknownSenders[id] = $"sid{id}";
        }
        internal string Format(Row row)
        {
            if (_formatted.TryGetValue(row, out var text)) return text;
            if (_formatted.Count >= EventLog.Bound * 2) _formatted.Clear();
            return _formatted[row] = ChatLogFormat.Format(row.Sender, row.Text, row.Target);
        }

        internal void AddSystem(string text)
        {
            Messages.Add(ShowSystem ? new Row("", text, ChatTarget.Everyone, null, false) : null);
            if (Messages.Count > EventLog.Bound) Messages.RemoveAt(0);
        }

        internal (List<string> Lines, List<HudColor?> Colors, List<bool> Leaders) Project(int offset)
        {
            int visibleCount = 0;
            foreach (var row in Messages) if (row.HasValue) visibleCount++;
            int start = ChatScroll.StartIndex(offset, visibleCount, ChatRenderer.MaxVisible);
            var lines = _lines; var colors = _colors; var leaders = _leaders;
            lines.Clear(); colors.Clear(); leaders.Clear();
            int index = 0;
            foreach (var optional in Messages)
            {
                if (optional is not { } row || index++ < start) continue;
                lines.Add(Format(row));
                colors.Add(row.Color);
                leaders.Add(row.Leader);
                if (lines.Count == ChatRenderer.MaxVisible) break;
            }
            foreach (string line in DirectoryLines)
            {
                lines.Add(line);
                colors.Add(null);
                leaders.Add(false);
            }
            int overflow = lines.Count - ChatRenderer.MaxVisible;
            if (overflow > 0)
            {
                lines.RemoveRange(0, overflow);
                colors.RemoveRange(0, overflow);
                leaders.RemoveRange(0, overflow);
            }
            return (lines, colors, leaders);
        }
    }

    // Preserve the unfiltered log positions so appending a local model warning
    // observes the same bounded history, scroll offset and directory-chat tail.
    private void CaptureChatWindow(ChatWindow window)
    {
        var world = _session.World;
        window.Messages.Clear();
        window.DirectoryLines.Clear();
        window.ShowSystem = !(_chatFilterChatsToAll && world.MyShipId.HasValue)
            && _chatPane.PassesFilter(false, false, ChatTarget.Everyone);
        for (int messageIndex = 0; messageIndex < world.Events.Chats.Count; messageIndex++)
        {
            var msg = world.Events.Chats[messageIndex];
            // An order to a drone has no text: without this it is a line with only a name.
            if (string.IsNullOrWhiteSpace(msg.Message) || !ChatLinePassesPaneFilter(world, msg))
            {
                window.Messages.Add(null);
                continue;
            }
            var ship = msg.SidSender >= 0 ? world.Ships.GetValueOrDefault(msg.SidSender) : null;
            if (string.IsNullOrEmpty(ship?.CharacterName)) ship = null;
            string sender = ship?.CharacterName ?? (msg.SidSender >= 0 ? window.UnknownSender(msg.SidSender) : "");
            bool leader = ship is not null && world.TeamLeaderShipIdFor(ship.SideId) == ship.ShipId;
            HudColor? color = null;
            if (ship is not null && world.TryGetSideColor(ship.SideId, out var r, out var green, out var b))
            {
                float scale = world.MyShipId == ship.ShipId ? 0.75f : 0.85f;
                color = new HudColor(r * scale, green * scale, b * scale, 1);
            }
            window.Messages.Add(new ChatWindow.Row(sender, msg.Message, (ChatTarget)msg.ChatTarget, color, leader));
        }
        var directory = CaptureDirectoryChatLines();
        for (int i = 0; i < directory.Count; i++)
        {
            var line = directory[i];
            var formats = _chatDirectoryFormats ??= [];
            if (!formats.TryGetValue(line, out var formatted))
            {
                if (formats.Count >= DirectoryChatLog.MaxLines * 2) formats.Clear();
                formats[line] = formatted = DirectoryChatLog.Format(line);
            }
            window.DirectoryLines.Add(formatted);
        }
    }

    /// <summary>P757 — does one world chat line pass the pane's channel filter?
    /// Native <c>ChatInfo::IsFromPlayer</c> is "sender ship exists and its
    /// PlayerInfo is human" (trekigc.cpp:4800-4802, clintlib.cpp:624); the
    /// port's world only names player ships (EXPORT_SHIP carries the character
    /// name, Server.Broadcast.cs), so "from player" ≡ the sender resolves to a
    /// non-empty character name. <c>BObjectModel</c> is the wire's own object-
    /// model flag. Called under the session gate.</summary>
    private bool ChatLinePassesPaneFilter(Allegiance.ClientCore.State.ClientWorld world, ChatMessage m)
    {
        bool fromPlayer = m.SidSender >= 0
            && world.Ships.TryGetValue(m.SidSender, out var ent)
            && !string.IsNullOrEmpty(ent.CharacterName);
        // P806 — native m_bFilterChatsToAll: a message to CHAT_EVERYONE while in
        // game is dropped before it reaches the pane (ReceiveChat,
        // trekigc.cpp:4493; toggle = idmFilterChatsToAll, WinTrek.cpp:4572).
        if (_chatFilterChatsToAll && (ChatTarget)m.ChatTarget == ChatTarget.Everyone
            && world.MyShipId is not null)
            return false;
        return _chatPane.PassesFilter(fromPlayer, m.BObjectModel, (ChatTarget)m.ChatTarget);
    }

    /// <summary>P757 — count of chat lines the pane's filter currently admits
    /// (the window/offset math runs over the filtered list, like native's
    /// filtered <c>ChatListPaneImpl</c>).</summary>
    private int FilteredChatCount()
    {
        var world = _session.World;
        lock (_session.Gate)
        {
            int n = 0;
            for (int i = 0; i < world.Events.Chats.Count; i++)
                if (ChatLinePassesPaneFilter(world, world.Events.Chats[i]))
                    n++;
            return n;
        }
    }

    /// <summary>P806 — apply the pane's TWO native filters (see the field remarks
    /// on <c>_chatPlayerChatsOnly</c>/<c>_lobbyChatTarget</c>):
    /// <list type="bullet">
    /// <item><c>m_bPlayerChatsOnly</c> (the Game Options chat filter,
    /// chatpane.cpp:146,228-233) — always applied;</item>
    /// <item>the LOBBY channel set, while the team lobby (ReadyCheck) is up:
    /// native <c>OnButtonBarChat</c> resets the list and adds the selected target
    /// plus Individual/IndividualNoFilter/Admin (teamscreen.cpp:3088-3112), with
    /// the Leaders button gated on team leadership (:3104-3116). In flight the
    /// list stays empty (native's console chat pane selects no channels,
    /// console.cpp:3439-3442).</item>
    /// </list>
    /// Every mutator rebuilds the view and snaps it to the live edge with
    /// autoscroll on (<c>UpdateContents</c>, chatpane.cpp:286-297, 340-358).</summary>
    private void ApplyChatPaneFilter()
    {
        _chatPane.SetPlayerChatsOnly(_chatPlayerChatsOnly);
        _chatPane.ResetChannels();
        if (ChatInTeamLobby)
            _chatPane.ApplyLobbyChatTarget(_lobbyChatTarget, IsTeamLobbyLeader());
        _lastChatCount = FilteredChatCount();
    }

    /// <summary>P806 — short label of the chat pane's filter state, drawn in the
    /// pane's header: the native players-only switch plus the lobby channel when
    /// the team lobby set one.</summary>
    private string ChatPaneFilterLabel()
    {
        string players = _chatPlayerChatsOnly ? "PLAYERS" : "ALL";
        if (ChatInTeamLobby)
            return $"{players} / {_lobbyChatTarget.ToString().ToUpperInvariant()}";
        return players;
    }

    /// <summary>HUD-10 — build the chat snapshot with the native compose state
    /// (console.cpp:524-529) and the per-line sender side colours
    /// (trekigc.cpp:4736-4741). P784 — all five compose states are live
    /// (ComposeMachine), the recipient label resolves the actual recipient name
    /// (UpdateComposedChat, console.cpp:1299-1338) and history lines carry the
    /// native leader flag (trekigc.cpp:4498).</summary>
    private (ChatTarget, string?, string?, string?, string?) _chatLabelKey;
    private string? _chatResolvedLabel;
    private string _chatInputCache = "";
    private string ChatInputText()
    {
        if (!_chatActive) return string.Empty;
        _chatInputCache ??= string.Empty;
        bool same = _chatBuffer.Length == _chatInputCache.Length;
        for (int i = 0; same && i < _chatBuffer.Length; i++) same = _chatBuffer[i] == _chatInputCache[i];
        if (!same) _chatInputCache = _chatBuffer.ToString();
        return _chatInputCache;
    }
    private HudChat? _chatModelCache, _chatProjectionSource, _chatProjection;
    private void RecordMissingStationModel(short typeId, string? model)
    {
        string name = _shopCatalog is { StationTypes: not null } catalog && catalog.StationTypes.TryGetValue(typeId, out var type)
            ? type.Name : $"Unknown station type {typeId}";
        if (_stationFallbackWarnings.Take(typeId, name, model) is not { } warning) return;
        if (string.IsNullOrEmpty(model)) Console.WriteLine($"[monogame] {warning}");
        _stationNotices.Add(warning);
    }
    private HudChat ProjectChatModel(HudChat source)
    {
        var (lines, colors, leaders) = _flightChatWindow.Project(source.Offset);
        if (!ReferenceEquals(source, _chatProjectionSource) || _chatProjection is null)
        {
            _chatProjectionSource = source;
            _chatProjection = source with { Lines = lines, LineColors = colors, LeaderLines = leaders };
        }
        _chatProjection.AdvanceAnimation(source.NowSeconds, source.ComposeProgress);
        return _chatProjection;
    }
    private HudChat BuildChatModel()
    {
        CaptureChatWindow(_flightChatWindow);
        NativeComposeState state = _composeVisualState;
        float composeProgress = ChatComposeProgress;
        Rendering.HudColor? side = null;
        string recipientLabel;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own)
                && world.TryGetSideColor(own.SideId, out float r, out float g, out float b))
                side = new Rendering.HudColor(r * 0.85f, g * 0.85f, b * 0.85f, 1f);

            // P784 — native UpdateComposedChat fills the compose line's
            // recipient box with the RESOLVED recipient (side name / wing name /
            // cluster name / ship name, console.cpp:1299-1338); resolve the same
            // names from the world, falling back to the plain channel tag.
            string? sideName = null, wingName = null, sectorName = null, shipName = null;
            if (_chatTarget == ChatTarget.Team)
            {
                if (world.SideRoster is { } roster)
                    for (int i = 0; i < roster.Sides.Length; i++)
                        if (roster.Sides[i].SideId == world.MySideId) { sideName = roster.Sides[i].Name; break; }
            }
            else if (_chatTarget == ChatTarget.Wing && world.MyShipId is { } meWing
                     && world.Ships.TryGetValue(meWing, out var wingOwn))
                wingName = Allegiance.ClientCore.State.WingNames.For(wingOwn.WingId);
            else if (_chatTarget == ChatTarget.FriendlySector && world.MyShipId is { } meSector
                     && world.Ships.TryGetValue(meSector, out var sectorOwn))
                sectorName = world.Clusters.TryGetValue(sectorOwn.SectorId, out var cluster) ? cluster.Name : null;
            else if (_chatTarget == ChatTarget.Individual
                     && _chatRecipient.IndividualShipId is { } individualShip
                     && world.Ships.TryGetValue(individualShip, out var picked) /* P818: the PICKED ship's name */)
                shipName = picked.CharacterName;
            var labelKey = (_chatTarget, sideName, wingName, sectorName, shipName);
            if (_chatLabelKey != labelKey || _chatResolvedLabel is null)
            {
                _chatLabelKey = labelKey;
                _chatResolvedLabel = ChatTargetLogic.ResolvedLabel(_chatTarget, sideName, wingName, sectorName, shipName);
            }
            recipientLabel = _chatResolvedLabel;
        }
        string input = ChatInputText();
        string filter = ChatPaneFilterLabel();
        int paneLines = ChatPaneLayout.ConfiguredLines(_hudSettings.ChatLines, ChatDocked);
        bool composing = state != NativeComposeState.NotComposing;
        if (_chatModelCache is not { } cached || cached.Offset != _chatPane.Offset || cached.Input != input
            || cached.Composing != composing || cached.Recipient != recipientLabel || cached.FilterLabel != filter
            || cached.ComposeState != state || cached.SideColor != side || cached.PaneLines != paneLines)
            _chatModelCache = new HudChat([], _chatPane.Offset, input, composing, _nowSeconds,
                recipientLabel, filter, state, composeProgress, side, [], [], paneLines);
        _chatModelCache.AdvanceAnimation(_nowSeconds, composeProgress);
        return _chatModelCache;
    }

    private float? CaptureOwnSignaturePercent(ClientWorld world, ShipEntity own, int stateM, bool groupFire, int selectedMount)
        => OwnSignaturePercent(world, OwnStatusData.SourceShip(own, world.Ships),
            (stateM & ShipControlState.WeaponsMask) != 0, groupFire, selectedMount,
            (stateM & ShipControlState.AfterburnerButton) != 0,
            (stateM & ShipControlState.CloakActive) != 0, world.MyCloaking);

    /// <summary>HUD-6 — native signature percentage = 100·signature / side
    /// c_gaSignature (WinTrek/console.cpp:865-866), evaluated on the SOURCE ship
    /// (a turret gunner reads the carrier's signature, console.cpp:845) with
    /// the native per-part gating in <see cref="OwnStatusData.SignaturePercent"/>.
    /// Unknown hull/side data leaves the readout absent rather than inventing a
    /// value.</summary>
    private Func<short, DataPartTypeIGC?>? _signatureResolvePart;
    private float? OwnSignaturePercent(ClientWorld world, ShipEntity entity,
        bool firing, bool groupFire, int selectedMount, bool afterburnerActive, bool cloakActive,
        float? cloaking)
    {
        short sideId = entity.SideId;
        if (_shopCatalog is null) return null;
        // HUD-6b — the per-frame LINQ hull scan is replaced by the catalogue
        // dictionary built once in Game1.Lifecycle (same cache HUD-4b uses).
        if (!_hullById.TryGetValue(entity.HullId, out var ownHull)) return null;
        float resistance = world.GlobalAttributesFor(sideId).Get(Allegiance.Core.Model.GlobalAttributeSet.Signature);
        return OwnStatusData.SignaturePercent(ownHull.Signature, entity.Loadout, _signatureResolvePart ??= ResolveFlightPart,
            firing, groupFire, selectedMount, afterburnerActive, cloakActive, resistance, cloaking);
    }

    /// <summary>
    /// P757 — the chat compose/send/focus flow, extracted from
    /// <see cref="UpdateFlying"/> as the production seam the interface tests
    /// drive (the P748 <c>HandleHangarQuitInput</c> discipline). Native rules:
    /// <c>TK_StartChat</c> opens the composer and removes focus from flight
    /// input (<c>m_pconsoleImage-&gt;StartChat(); m_ptrekInput-&gt;SetFocus(false)</c>,
    /// WinTrek.cpp:9441-9446 — the port's equivalent is the composing gate in
    /// <see cref="UpdateFlying"/>); while composing, Enter sends the line via
    /// <see cref="SendChatLine"/> and Backspace deletes the previous character;
    /// Tab cycles the recipient while the buffer is empty (native
    /// <c>ConsoleImage::OnTab</c>, console.cpp:2747-2755). Text itself arrives
    /// through Window.TextInput (<see cref="OnTextInput"/>). Enter is ignored
    /// while the quick-chat menu is open (its keys are navigation).
    /// <para>P761 — the same handler also drives the character-sheet profile
    /// editor's Enter (apply) / Backspace (delete) edges, and both surfaces are
    /// composing gates, so neither typing a chat line nor typing a description
    /// can fly the ship.</para>
    /// </summary>
    private void HandleChatCompose(KeyboardState ks)
    {
        bool profileWasEditing = HandleChatProfileInput(ks);

        bool enter = ActionDown(ks, "StartChat");
        if (!ChatInputBlocked && !_qcMenuOpen && !profileWasEditing && enter && !_enterWasDown)
        {
            if (ChatBriefingVisible)
                DismissChatBriefing();   // P271 — Enter closes the briefing popup, doesn't open chat
            else if (LiveComposeState != NativeComposeState.NotComposing)
            {
                // P784 — native OnChar VK_RETURN (console.cpp:2359-2368): an
                // empty buffer quits; text sends through the state's send path
                // and every send ends in QuitComposing (console.cpp:1618-1620).
                if (_chatBuffer.Length == 0)
                    SetComposeState(NativeComposeState.NotComposing);
                else if (LiveComposeState == NativeComposeState.Shell)
                {
                    // Shell compose does NOT send chat — it runs
                    // ParseShellCommand (console.cpp:1612-1614).
                    RunShellCommand(_chatBuffer.ToString());
                    SetComposeState(NativeComposeState.NotComposing);
                }
                else
                {
                    SendChatLine();
                    SetComposeState(NativeComposeState.NotComposing);
                }
            }
            else
            {
                // SIM-0319 — native StartChat() plays chatKeySound before it
                // opens the composer (console.cpp:2423; sounddef.mdl:324 text wave).
                if (ChatKeySound.OnStartChat())
#if SMALLGAME
                    PlayChatKeySound();
#else
                    _sound?.PlayChatKey();
#endif
                // P818 — native StartComposing runs the new recipient's Reset(true)
                // before the first keystroke (console.cpp:1656): ships that left the
                // mission drop out, and an Individual recipient that is yourself or a
                // drone becomes a Team chat (console.cpp:255-266).
                ResetChatSubjectOnStart();
                SetComposeState(NativeComposeState.Chat);   // console.cpp:2423-2431
            }
        }
        _enterWasDown = enter;

        if (_chatActive)
        {
            // Backspace deletes the previous character — TEXT ENTRY, so it is an
            // allow-listed raw key (not a game command; it only edits the line).
            bool back = ks.IsKeyDown(XnaKeys.Back);
            if (back && !_backWasDown && _chatBuffer.Length > 0)
                _chatBuffer.Length -= 1;
            _backWasDown = back;

            // P456 — Tab cycles the recipient while the compose buffer is empty
            // (or holds only a leading space), mirroring native's OnTab
            // (console.cpp:2747-2755): CycleChatTarget with *pcc=='\0'||' '. With
            // typed text, native does name completion instead — out of scope
            // (P456b), so Tab is a no-op then. Edge-detected with its own flag so
            // holding Tab never re-fires, and separate from the minimap-toggle
            // flag below (mutually exclusive via the composing gate).
            bool chatTab = ActionDown(ks, "CycleChatTarget");
            if (chatTab && !_chatTabKeyWasDown && ChatTargetLogic.CanCycleWhileComposing(_chatBuffer.ToString()))
            {
                // P818 — a cycle leaves the picked individual/group behind: native
                // SetRecipient purges the subject list first (console.cpp:274), and the
                // no-allies cycle's `default` case sends a picked Group/Individual to
                // Wing (console.cpp:2684-2687), which ChatTargetLogic.Next reproduces.
                _chatRecipient.SetChannel(ChatTargetLogic.Next(_chatTarget));
                // P784 — the channel-filter mode's channel set follows the
                // compose recipient (native AddChannel rebuilds the view,
                // chatpane.cpp:340-345), so a mid-compose Tab cycle re-applies
                // it while the pane filter is in its channel mode.
                if (ChatInTeamLobby) ApplyChatPaneFilter();
                Console.WriteLine($"[monogame] chat target -> {_chatTarget} ({ChatTargetLogic.ComposeLabel(_chatTarget).Trim()})");
            }
            _chatTabKeyWasDown = chatTab;
        }
    }

    /// <summary>P784 — the port of native <c>SetComposeState</c>
    /// (console.cpp:1072-1091): writes the live compose state and keeps
    /// <c>_chatActive</c> ("a keyboard composer owns typing") in sync — Chat
    /// and Shell are the typing states (native IsTakingKeystrokes accepts
    /// characters from both, console.cpp:2335-2338). Leaving a typing state
    /// clears the typed text, like native <c>QuitComposing</c> and
    /// <c>StartComposing</c> (<c>m_strTypedText.SetEmpty()</c>,
    /// console.cpp:1641,1659).</summary>
    private void CancelChatComposition()
    {
        SetComposeState(LiveComposeState == NativeComposeState.Command ? NativeComposeState.Chat : NativeComposeState.NotComposing);
    }

    private void SetComposeState(NativeComposeState next)
    {
        _composeState = next;
        _chatActive = next is NativeComposeState.Chat or NativeComposeState.Shell;
        if (!_chatActive) _chatBuffer.Clear();
    }

    /// <summary>P784 — the shell compose's send path: native
    /// <c>SendChat</c> routes a Shell-state line to
    /// <c>trekClient.ParseShellCommand</c> instead of the chat relay
    /// (console.cpp:1612-1614); the shipped shell commands are
    /// <c>!mute &lt;player&gt;</c> / <c>!unmute &lt;player&gt;</c> by character
    /// name (clintlib/clintlib.cpp:2277-2296) and an unrecognised line is
    /// silently dropped (the <c>bCommand</c> result is ignored). The port's
    /// mute store is <see cref="Allegiance.ClientCore.State.ClientWorld.SetPilotMuted"/>.</summary>
    private void RunShellCommand(string line)
    {
        lock (_session.Gate)
        {
            var result = ShellCommands.Parse(line, _session.World.Ships);
            if (!result.Handled)
            {
                // P871b — the directory channel has no ship on the roster, so a
                // `!mute <callsign>` naming a DIRECTORY sender falls through to the
                // directory relay's mute (the port extension's use of native's
                // per-player mute; clintlib/clintlib.cpp:2281-2296,
                // WinTrek.cpp:3731-3734). Native's shell resolves by player name.
                string arg = line.TrimStart();
                bool unmute = arg.StartsWith("!unmute ", StringComparison.OrdinalIgnoreCase);
                if ((unmute || arg.StartsWith("!mute ", StringComparison.OrdinalIgnoreCase))
                    && SetDirectorySenderMuted(arg[(unmute ? "!unmute ".Length : "!mute ".Length)..].Trim(), !unmute))
                    return;
                Console.WriteLine($"[monogame] shell (dropped, native unknown shell line) >> {line}");
                return;
            }
            _session.World.SetPilotMuted(result.ShipId, result.Mute);
            Console.WriteLine($"[monogame] shell >> {(result.Mute ? "!mute" : "!unmute")} {result.Name} (ship {result.ShipId})");
        }
    }

    private void HandleChatHistory(KeyboardState ks)
    {
        // P626 — chat buffer scroll (TK_PrevCommMsg/NextCommMsg/ChatPageUp/Down).
        // Edge-triggered, applies whenever the chat pane is showing (flight, not
        // inside the quick-chat menu, and not while the help manual owns the
        // page keys). Steps/page are clamped against the live
        // log length by ChatScroll. A freshly-arrived line snaps a scrolled-back
        // view to the live edge (offset -> 0) so the pane never lingers on stale
        // history over new activity.
        if (!_qcMenuOpen && !ChatHelpVisible)
        {
            // P806 — one-shot: seed the pane's players-only switch (native
            // m_bPlayerChatsOnly, chatpane.cpp:146) from the saved Game Options
            // preference. The channel list stays EMPTY in flight, exactly like
            // native's console chat pane (console.cpp:3439-3442).
            if (!_chatPaneFilterSeeded)
            {
                _chatPaneFilterSeeded = true;
                var prefs = IntroPreferences.Load();
                _chatPlayerChatsOnly = prefs.ChatFilterPlayersOnly;
                _chatFilterChatsToAll = prefs.FilterChatsToAll;   // native default true
                ApplyChatPaneFilter();
            }
            // P757 — the chat pane's history view is the ChatPaneModel now
            // (native chatpane.cpp): new lines scroll only while autoscroll is
            // on, a paused pane keeps its content (offset grows with the log),
            // and the ten-second resume timer runs on the game clock.
            int chatCount = FilteredChatCount();
            if (chatCount != _lastChatCount)
            {
                _chatPane.OnMessagesAppended(chatCount - _lastChatCount, chatCount, ChatRenderer.MaxVisible);
                _lastChatCount = chatCount;
            }
            _chatPane.Tick(_nowSeconds);

            bool pgUp = ActionDown(ks, "ChatPageUp");
            if (pgUp && !_chatPgUpWasDown) _chatPane.PageUp(chatCount, ChatRenderer.MaxVisible, _nowSeconds);
            _chatPgUpWasDown = pgUp;
            bool pgDn = ActionDown(ks, "ChatPageDown");
            if (pgDn && !_chatPgDnWasDown) _chatPane.PageDown(chatCount, ChatRenderer.MaxVisible, _nowSeconds);
            _chatPgDnWasDown = pgDn;
            bool msgUp = ActionDown(ks, "PrevCommMsg");
            if (msgUp && !_chatMsgUpWasDown) _chatPane.ScrollBy(+1, chatCount, ChatRenderer.MaxVisible, _nowSeconds);
            _chatMsgUpWasDown = msgUp;
            bool msgDn = ActionDown(ks, "NextCommMsg");
            if (msgDn && !_chatMsgDnWasDown) _chatPane.ScrollBy(-1, chatCount, ChatRenderer.MaxVisible, _nowSeconds);
            _chatMsgDnWasDown = msgDn;

            // P806 — the native Game Options "Filter Chats" switch (the pane's
            // m_bPlayerChatsOnly, chatpane.cpp:146,228-233; the menu item is
            // WinTrek.cpp:4570-4572/4706-4722). Toggles non-player chatter
            // filtering and persists the choice. (The old Alt+C All/Players/
            // Channel CYCLE is gone: native selects channels from the lobby chat
            // target buttons, not with a cycle — teamscreen.cpp:3085-3101.)
            bool filterKey = ActionDown(ks, "ChatPaneFilter");
            if (filterKey && !_chatPaneFilterWasDown)
            {
                _chatPlayerChatsOnly = !_chatPlayerChatsOnly;
                SaveChatFilterPreference();
                ApplyChatPaneFilter();
                Console.WriteLine($"[monogame] chat filter -> {ChatPaneFilterLabel()}");
            }
            _chatPaneFilterWasDown = filterKey;
        }

    }
    /// <summary>Open the quick-chat menu at its root (<c>mainMenu</c>). No-op if
    /// the data failed to load.</summary>
    private void OpenQuickChat()
    {
        if (_quickChatDb?.MainMenu is not { } root)
            return;
        _qcMenuOpen = true;
        _qcMenuPath = new List<QuickChatMenu> { root };
        _qcMenuNode = root;
        // Prime the rising-edge set so the R that just opened the menu is not
        // also consumed as a selection on this same frame.
        _qcKeysPrev.Clear();
        foreach (var c in root.Choices)
            if (CharToXnaKey(c.Key) is { } k)
                _qcKeysPrev.Add(k);
        Console.WriteLine("[monogame] quick-chat menu (R closes via ESC; select by shortcut key)");
    }

    /// <summary>Handle one frame of quick-chat menu navigation: shortcut keys
    /// descend into submenus or send leaf commands (rising-edge detected via
    /// <see cref="_qcKeysPrev"/>). Escape is handled in <see cref="Update"/>.</summary>
    private void NavigateQuickChat(KeyboardState ks)
    {
        if (_qcMenuNode is not { } node)
            return;

        foreach (var choice in node.Choices)
        {
            if (CharToXnaKey(choice.Key) is not { } key)
                continue;
            bool down = ks.IsKeyDown(key);
            if (down && !_qcKeysPrev.Contains(key))
            {
                if (choice.Submenu is { } sub)
                {
                    DescendQuickChat(sub);
                }
                else if (choice.Send is { } sa)
                {
                    SendQuickChatLeaf(sa);
                }
                break;   // one selection per frame
            }
        }

        // Remember this frame's down-state for next frame's rising-edge test,
        // computed against the (possibly descended) current menu.
        _qcKeysPrev.Clear();
        if (_qcMenuNode is { } cur)
            foreach (var c in cur.Choices)
                if (CharToXnaKey(c.Key) is { } k && ks.IsKeyDown(k))
                    _qcKeysPrev.Add(k);
    }

    /// <summary>Send a leaf quick-chat command: a real <c>CHATMESSAGE</c> whose
    /// <c>voiceOver</c> is the command's sonic-chat index, with native null text
    /// (the receiver derives the spoken caption), and — P457 —
    /// whose <c>CommandID</c> + <c>OidTarget</c>/<c>OtTarget</c> carry the
    /// command's resolved order and target (native <c>SendQuickChat</c> →
    /// <c>SendChatInternal</c>, console.cpp:1592-1596). A voice-only line (no
    /// resolvable target / <c>cidNone</c>) sends <c>CommandID = c_cidNone</c>,
    /// exactly as today. The voice is NOT played locally here — the server relays
    /// the sender's own echo back into <see cref="Events.Chats"/>, and
    /// the ClientWorld sound-event path voices that single copy.
    /// Closes the menu.</summary>
    private void SendQuickChatLeaf(QuickChatSendAction send)
    {
        // Native quick-chat command selection, not queued-order acceptance (WinTrek.cpp:986).
        _session.World.AcknowledgeTrainingCommand(send.CommandId);
        CloseQuickChat();
        var order = ResolveQuickChatOrder(send);
        var channel = send.Target;
        if (ChatTrainingActive)
        {
            // M4 teaches that quickcomm retains the last chat recipient
            // (mission4.cpp:279-282; console.cpp:1592-1596).
            foreach (var recipient in CurrentChatSendPlan())
            {
                if (!recipient.LocalOnly)
                    _session.SendChat("", recipient.Target, oidRecipient: recipient.OidRecipient,
                        voiceOver: (short)send.Entry.Index, commandId: order.CommandId,
                        oidTarget: order.OidTarget, otTarget: (short)order.OtTarget, absentMessage: true);
                if (recipient.EchoLocally)
                    lock (_session.Gate)
                        _session.World.ReceiveChat(new ChatMessage { Message = "", MessageIsAbsent = true,
                            SidSender = _session.World.MyShipId ?? -1, ChatTarget = (int)recipient.Target,
                            OidRecipient = recipient.OidRecipient, VoiceOver = (short)send.Entry.Index,
                            CommandID = order.CommandId, OidTarget = order.OidTarget, OtTarget = (short)order.OtTarget });
            }
            channel = _chatTarget;
        }
        else
            _session.SendChat("", send.Target,
                voiceOver: (short)send.Entry.Index,
                commandId: order.CommandId,
                oidTarget: order.OidTarget,
                otTarget: (short)order.OtTarget,
                absentMessage: true);
        Console.WriteLine($"[monogame] quick-chat >> #{send.Entry.Index} \"{send.Entry.Caption}\" ({channel}) " +
                          $"cmd={(order.CarriesOrder ? order.CommandId : (short)OrderChange.CidNone)} target=({order.OtTarget}, {order.OidTarget})");
    }

    /// <summary>P457 — resolve the leaf command's order target against the live
    /// client state (own ship/side/position, T-selected target, P424 queued order,
    /// same-sector candidates) and produce the wire <c>CommandID</c> + target.</summary>
    private ResolvedQuickChatOrder ResolveQuickChatOrder(QuickChatSendAction send)
    {
        var world = _session.World;
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is not { } up)
            return new ResolvedQuickChatOrder(OrderChange.CidNone, (IgcObjectType)(-1), -1);
        List<CandidateObject> cands;
        lock (_session.Gate)
            cands = GatherSectorCandidates(world.Ships, world.Warps, world.Stations, world.Asteroids,
                                           me, own.SectorId, ShipRoleBits, StationRoleBits);
        return QuickChatOrderResolver.Resolve(
            send.CommandId, send.TargetTypeMask, send.AbilityMask,
            me, world.MySideId, up.Position,
            _autoTarget, world.MyQueuedCommand, cands);
    }

    private void DescendQuickChat(QuickChatMenu sub)
    {
        _qcMenuPath.Add(sub);
        _qcMenuNode = sub;
    }

    /// <summary>Back out one menu level, or close the menu entirely when already
    /// at the top — never quits the game (same care P214 took with chat's
    /// Escape).</summary>
    private void BackQuickChat()
    {
        if (_qcMenuPath.Count <= 1)
            CloseQuickChat();
        else
        {
            _qcMenuPath.RemoveAt(_qcMenuPath.Count - 1);
            _qcMenuNode = _qcMenuPath[^1];
        }
    }

    private void CloseQuickChat()
    {
        _qcMenuOpen = false;
        _qcMenuNode = null;
        _qcMenuPath.Clear();
        _qcKeysPrev.Clear();
    }

    /// <summary>Map a <c>QuickChatMenuItem.char</c> shortcut (a digit or ASCII
    /// letter, as in the real data) to a MonoGame <c>Keys</c> value. Returns
    /// null for anything unusual (not a digit/letter).</summary>
    private static Keys? CharToXnaKey(char c)
    {
        if (c >= '0' && c <= '9') return Keys.D0 + (c - '0');
        if (c >= 'A' && c <= 'Z') return Keys.A + (c - 'A');
        if (c >= 'a' && c <= 'z') return Keys.A + (c - 'a');   // physical key, not shifted
        return null;
    }
    private void OnTextInput(object? sender, TextInputEventArgs e) => TypeCharacter(e.Character);

    /// <summary>One typed character, from the window or from the page around the game.</summary>
    internal void TypeCharacter(char c)
    {
        if (ChatTextBlocked) return;
        if (c == '\r' || c == '\n' || c == '\b' || c == (char)27) // Enter / Back / Esc
            return;
        if (c < 32 || c == 127)
            return;

#if !SMALLGAME
        if (_state == ClientState.Lobby && _editingLanPassword)
        {
            if (c <= 126 && _lanJoinPassword.Length < 15) _lanJoinPassword.Append(c);
            return;
        }

        // P853b — the team lobby's TEAM NAME edit box owns typed text while it is
        // open (native's teamNameEditPane, teamscreen.cpp:887/897: max length
        // c_cbName - 1 = 24). Same Window.TextInput path as the chat line and the
        // lobby filter, so editing feels identical and needs no new input plumbing.
        if (_state == ClientState.ReadyCheck && _teamNameEditing)
        {
            if (_teamNameBuffer.Length < State.TeamNameEdit.MaxLength)
                _teamNameBuffer.Append(c);
            return;
        }

        if (_state == ClientState.Lobby && _filterActive)
        {
            if (_filterBuffer.Length < MaxFilterLen)
            {
                _filterBuffer.Append(c);
                RebuildVisibleRows();   // narrow the visible list live as you type
            }
            return;
        }

        // P761 — the find-player popup's edit box (native FindDialogPopup: the
        // edit pane owns typed text until Enter submits the search).
        if (_state == ClientState.Lobby && _findPlayerActive)
        {
            if (_findBuffer.Length < MaxFilterLen)
                _findBuffer.Append(c);
            return;
        }

        if (_state == ClientState.Intro)
        {
            if (_introView == IntroView.HostLan)
                _hostLanScreen.Type(c);
            else if (_introView is IntroView.FindServer or IntroView.DirectConnect or IntroView.JoinLink && _editingLanPassword)
            {
                if (c <= 126 && _lanJoinPassword.Length < 15) _lanJoinPassword.Append(c);
            }
            else if (_introView == IntroView.Main && IntroScreenModel.TypesPilotName(c, _introEditingPilot) && _pilotBuf.Length < 24)
                _pilotBuf.Append(c);
            else if (_introView == IntroView.DirectConnect && _introEditingDirect && _directBuf.Length < 128)
                _directBuf.Append(c);
            else if (_introView == IntroView.CreateGame)
                _createGame.TypeName(c.ToString());   // P871 — game-name edit box
            else if (_introView == IntroView.Start)
                TypeInStartWindow(c);   // LA1 — the search on the Controls tab
            return;
        }

#endif
        if (ChatFlying && _chatActive)
        {
            // P784 — native OnChar's special characters (console.cpp:2386-2396):
            // '`'/'~' quit composing and open the main quick-chat menu; '!' —
            // while composing a plain CHAT with an EMPTY buffer — switches the
            // compose to the SHELL state (the '!' itself stays in the buffer,
            // console.cpp:2388-2396).
            if (c is '`' or '~')
            {
                SetComposeState(NativeComposeState.NotComposing);   // QuitComposing
                OpenQuickChat();                                    // OpenMainQuickChatMenu
                return;
            }
            if (c == '!' && LiveComposeState == NativeComposeState.Chat && _chatBuffer.Length == 0)
                SetComposeState(NativeComposeState.Shell);
            if (_chatBuffer.Length < MaxChatLen)
            {
                _chatBuffer.Append(c);
                // SIM-0318 — native OnChar plays chatKeySound for every
                // printable key while composing past the mouse-command state
                // (console.cpp:2337; sounddef.mdl:324 text wave).
                if (ChatKeySound.OnChar(LiveComposeState))
#if SMALLGAME
                    PlayChatKeySound();
#else
                    _sound?.PlayChatKey();
#endif
            }
            return;
        }

#if !SMALLGAME
        // P761 — the character sheet's profile editor draft (native's edit pane
        // owns typed text until Apply).
        if (_state == ClientState.Flying && _pilotProfile.Editing)
        {
            _pilotProfile.Append(c);
            return;
        }
#endif
    }

    private NativeComposeState _composeVisualState = NativeComposeState.NotComposing;
    // P770 review: the live compose state for sound decisions. _composeVisualState
    // only updates in UpdateConsoleOverlay and lags a frame (and stays Chat while the
    // pane slides out), so it is not native's m_csComposeState.
    // P784 — _composeState IS the live m_csComposeState now (all five states);
    // Quick stays derived from the quick-chat menu bool (the port's adaptation
    // of native StartQuickChat, console.cpp:1508-1532).
    private NativeComposeState LiveComposeState =>
        _qcMenuOpen ? NativeComposeState.Quick
        : _composeState;
    private void UpdateChatComposition()
    {
        // The compose panel slides on the compose state, not the overlay mask.
        // P784 — the mouse-command/command/shell states slide the pane too
        // (native SetComposeState drives ComposeState, dialog.mdl:5355-5387);
        // MouseCommand shows the chatmouse art exactly like native's
        // c_csComposeMouseCommand pane.
        _paneSlides.SetTarget(SlidingPane.ChatComposition, _nowSeconds,
            _composeState != NativeComposeState.NotComposing || _qcMenuOpen ? 1f : 0f);
        // Keep the compose panel's visual state while it slides out (native
        // Show(false) animates the pane off screen rather than popping it).
        // P784 — every live compose state now drives the slide target and the
        // ComposingPane art variant; not just Chat/Quick.
        if (LiveComposeState != NativeComposeState.NotComposing)
            _composeVisualState = LiveComposeState;
        else if (_paneSlides.IsOff(SlidingPane.ChatComposition, _nowSeconds))
            _composeVisualState = NativeComposeState.NotComposing;
    }

    private float ChatComposeProgress =>
        _paneSlides.Progress(SlidingPane.ChatComposition, _nowSeconds);

}
