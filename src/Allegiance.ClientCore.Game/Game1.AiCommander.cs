using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.Tools.McpSpawner;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// AC1 — the player of an offline skirmish hands the command (money, research, builders, miners) to the side's bot commander and takes it
/// back at any moment, whoever flies the ship. Port addition, no native counterpart.
/// <para>Who commands is kept by the battle itself (<see cref="SkirmishHost.PlayerCommands"/>), so it ends with it. Here are the key, the
/// acts that take the command, and the player's part of the server's team leader and money.</para>
/// </summary>
public sealed partial class Game1
{
    internal const string AiCommanderKey = "ToggleAiCommander";

    private bool _commandKeyWasDown;
    private KeyBinding? _commandChord;                       // the chord that was just used, until its key is let go
    private (long Mission, short Side)? _commandBattle;
    private bool _commandMoved;                              // in this battle; until then nothing differs from a battle without the switch
    private double _commandSeatRetryAt;
    private Dictionary<short, DroneOrder>? _playerOrders;    // the player's last order to each ship of this battle
    private (InvestmentBucket Item, bool Partial, double Until)? _playerWish;
    private Rectangle _aiCommanderBox;

    // ---- the key ----

    /// <summary>Every frame, in every state of the game and before anything returns early.</summary>
    private void UpdateAiCommander(KeyboardState keys)
    {
        FollowCommandBattle();
        if (!_proofEnabled && !IsActive) keys = default;
        var chord = KeyOf(AiCommanderKey);
        bool down = KeyBindingStore.Instance.Map.IsDownMostSpecific(keys, AiCommanderKey);
        bool pressed = down && !_commandKeyWasDown && _state is ClientState.Flying or ClientState.ReadyCheck or ClientState.SideSelect
            && !(_keyBindVisible && _keyBindController.Phase == KeyBindPhase.Capture)                   // the key is being chosen
            && !(_chatActive && (chord.Modifiers & (InputModifiers.Alt | InputModifiers.Control)) == 0);   // the key is a letter
        _commandKeyWasDown = down;
        if (pressed)
        {
            _commandChord = chord;
            if (WhyNoAiCommander() is { } no) { SayAboutAiPilot(no); _sound?.PlayError(); }
            else MoveCommand(!_skirmish!.PlayerCommands, "the key");
        }
        SettleCommandSeat();
        BuyTheWish();
    }

    private KeyboardState WithoutAiCommanderKey(KeyboardState keys)
    {
        if (_commandChord is not { } chord) return keys;
        if (!keys.IsKeyDown(chord.Key)) { _commandChord = null; return keys; }
        return new KeyboardState(keys.GetPressedKeys().Where(k => k != chord.Key).ToArray());
    }

    /// <summary>Null when the command can move here and now, else what to tell the player.</summary>
    private string? WhyNoAiCommander()
    {
        if (_skirmish is not { } battle || !battle.AllowsAiCommander || TrainingActive || Rewatching || _benchmark is not null)
            return "The AI commander is only available in the offline skirmish.";
        lock (_session.Gate)
        {
            if (_session.World.GameOverResult is not null) return "The battle is over.";
            if (_seatChange is not null || LocalSpectating || _session.World.MySideId is not >= 0) return "Join a side first: you command the side you fly for.";
        }
        return null;
    }

    // ---- the seat ----

    private void MoveCommand(bool player, string by)
    {
        if (_skirmish is not { } battle || battle.PlayerCommands == player) return;
        battle.SetPlayerCommands(player, player ? null : _playerOrders?.Values.ToArray());
        _commandMoved = true;
        _playerWish = null;
        _humanCommanderSeat = (-1, -1);
        _humanCommanderRetryAt = _commandSeatRetryAt = 0;
        SayAboutAiPilot(player ? "You command now. The AI buys and orders nothing until you hand the command back."
            : "The AI commands now. It goes on with the side as you leave it.");
        _sound?.PlayPositiveClick();
        Console.WriteLine($"[ai-commander] {(player ? "the player commands" : "the AI commands")}: {by}");
    }

    /// <summary>Every battle begins as the skirmish menu says, so a change ends with the battle and with the side it was made for.</summary>
    private void FollowCommandBattle()
    {
        if (_skirmish is not { } battle) { ForgetCommandBattle(null); return; }
        (long, short)? now;
        bool over;
        lock (_session.Gate)
        {
            now = _session.World.MySideId is >= 0 and var side ? (_session.World.MissionGeneration, side) : null;
            over = _session.World.GameOverResult is not null;
        }
        if (!over && (now is null || now == _commandBattle)) return;
        if (battle.PlayerCommands != battle.MenuSaysPlayer) battle.SetPlayerCommands(battle.MenuSaysPlayer);
        ForgetCommandBattle(over ? _commandBattle : now);
    }

    private void ForgetCommandBattle((long, short)? battle)
    {
        _commandBattle = battle;
        _commandMoved = false;
        _playerWish = null;
        _playerOrders?.Clear();
    }

    /// <summary>The player's part of handing back: the server's team leader and the money go to the bot commander, with the ordinary messages.
    /// The player's part of taking over is in <see cref="UpdateSkirmish"/>, as for a battle that starts that way.</summary>
    private void SettleCommandSeat()
    {
        if (!_commandMoved || _skirmish is not { PlayerCommands: false } battle || _nowSeconds < _commandSeatRetryAt) return;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is not { } me || world.MySideId is not (>= 0 and var side) || world.TeamLeaderShipIdFor(side) is not { } leader) return;
            short? pays = world.AutoDonateTargetByShipId.TryGetValue(me, out short to) ? to : null;
            if (leader != me)
            {
                if (pays == leader) return;
                _session.SendAutoDonate(leader);
            }
            else
            {
                // The bot commander of a battle that began with the player's command needs a moment to take its place.
                if (battle.BotCommanderShip(side) is not { } commander) return;
                _session.SendSetTeamLeader(side, commander);
                _session.SendAutoDonate(commander, Math.Max(0, world.MyMoney ?? 0));
                world.ZeroOwnWallet();   // the server's echo does not debit the giver
            }
            _commandSeatRetryAt = _nowSeconds + 1;
        }
    }

    // ---- the player commands, so the player has the command ----

    private void TakeCommandBy(string act)
    {
        if (_skirmish is { PlayerCommands: false } && WhyNoAiCommander() is null) MoveCommand(true, act);
    }

    partial void PlayerOrders(short ship, short command, short targetType, short target)
    {
        if (ship == _session.World.MyShipId || WhyNoAiCommander() is not null) return;   // an order to oneself is flying
        TakeCommandBy("a fleet order");
        if (ship >= 0) (_playerOrders ??= [])[ship] = new(ship, command, targetType, target);
    }

    private void PlayerBuys() => TakeCommandBy("a purchase");

    /// <summary>While the AI commands, the side's money is not in the player's purse. Wanting to buy takes the command; the purchase follows as
    /// soon as the money is here.</summary>
    private void PlayerWantsToBuy(InvestmentPaneModel pane, bool partial)
    {
        if (_skirmish is not { PlayerCommands: false } || WhyNoAiCommander() is not null
            || pane.Current is not { } item || pane.PercentBought(item) >= 100 || !pane.LacksOnlyMoney(item)) return;
        TakeCommandBy("a purchase");
        _playerWish = (item, partial, _nowSeconds + 10);
    }

    private void BuyTheWish()
    {
        if (_playerWish is not { } wish) return;
        if (_nowSeconds >= wish.Until) { _playerWish = null; return; }
        lock (_session.Gate) if (!_session.World.IsTeamLeader || !(_session.World.MyMoney > 0)) return;
        var pane = BuildInvestmentModel();
        var item = wish.Item;          // whatever tab the pane shows by now
        if (!pane.CanInvest(item)) return;
        // Every bot gives its purse by itself; a second is enough for all of them.
        if (!wish.Partial && pane.MyMoney < pane.RemainingMoney(item) && wish.Until - _nowSeconds > 8) return;
        _playerWish = null;
        int amount = wish.Partial ? pane.PartialInvestAmount(item) : pane.InvestAmount(item);
        if (amount <= 0) return;
        _session.SendBucketDonate(item.Id, amount);
        Console.WriteLine($"[ai-commander] the money is here: INVEST bucket {item.Id} -> ${amount}");
    }

    /// <summary>The vote (<c>#mutiny</c>, FedSrv/fsmission.cpp:6098-6143) takes half a minute and would leave the bot commander at work.</summary>
    private bool TakeCommandWithoutVote(string text)
    {
        if (!text.Equals("#mutiny", StringComparison.OrdinalIgnoreCase) || _skirmish is not { PlayerCommands: false } || WhyNoAiCommander() is not null) return false;
        TakeCommandBy("#mutiny");
        return true;
    }

    // ---- the line on the HUD ----

    internal static string AiCommanderLine(bool player, string key) => player ? $"YOU COMMAND - {key}: AI" : $"AI COMMANDS - {key}: you";

    /// <summary>What this file, the AI pilot and the bomb run's popup (BM1) draw over the HUD, as one place to keep clear.</summary>
    private Rectangle OwnLines => _bombBox.IsEmpty ? OwnTextLines : OwnTextLines.IsEmpty ? _bombBox : Rectangle.Union(OwnTextLines, _bombBox);

    private Rectangle OwnTextLines => _aiPilotBox.IsEmpty ? _aiCommanderBox : _aiCommanderBox.IsEmpty ? _aiPilotBox : Rectangle.Union(_aiPilotBox, _aiCommanderBox);

    /// <summary>Under the AI pilot's line, or in its place while the player flies: beside it stands the chat.</summary>
    private void DrawAiCommanderLine()
    {
        _aiCommanderBox = Rectangle.Empty;
        if (AiLinesAlpha <= 0f || _state != ClientState.Flying || _hudHidden || _frame.Result is not null || PageFillsWindow || WhyNoAiCommander() is not null) return;
        bool player = _skirmish!.PlayerCommands, modern = ActiveHud.Id == HudSkinIds.Modern;
        var ink = modern ? new Color(120, 220, 255) : PortLineInk;
        string text = HudFormat.Printable(AiCommanderLine(player, KeyOf(AiCommanderKey).Label));
        const float scale = 0.8f;
        // In a deathmatch native's badge for the kills stands under the pilot's line and ends at 177 (HudConsoleFormat.KillsBadgeAnchor).
        int top = _aiPilotBox.IsEmpty ? 108 : _session.World.MissionGoals.IsDeathMatchGame ? 180 : _aiPilotBox.Bottom + 1;
        var size = _hudSmall.MeasureString(text) * scale;
        _aiCommanderBox = new Rectangle(12, top, (int)size.X + 32, (int)size.Y + 6);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _spriteBatch.Draw(_whitePixel, _aiCommanderBox, PortLinePlate(new Color(8, 12, 18, 210)) * AiLinesAlpha);
        if (!HudInk.Classic) _spriteBatch.Draw(_whitePixel, new Rectangle(_aiCommanderBox.X, _aiCommanderBox.Y, _aiCommanderBox.Width, 1), ink * AiLinesAlpha);
        var mark = new Rectangle(_aiCommanderBox.X + 9, _aiCommanderBox.Y + _aiCommanderBox.Height / 2 - 4, 8, 8);
        _spriteBatch.Draw(_whitePixel, mark, ink * AiLinesAlpha);
        if (player) _spriteBatch.Draw(_whitePixel, new Rectangle(mark.X + 2, mark.Y + 2, 4, 4), PortLinePlate(new Color(8, 12, 18)) * AiLinesAlpha);   // hollow: the bot is off
        _spriteBatch.DrawString(_hudSmall, text, new Vector2(_aiCommanderBox.X + 24, _aiCommanderBox.Y + 3), (modern ? Color.White : ink) * AiLinesAlpha, 0f,
            Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.End();
    }
}
