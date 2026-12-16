using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Net;
using DotNetGE.Systems;

namespace CrateDash;

/// <summary>
/// Crate Dash as a network Client sees it (ADR 0005): it runs none of the rules. The Server's Hero, crates and walls arrive as replicated Components, and what the player holds down goes
/// back to the Server as a <see cref="DriveRequest"/> whenever it changes. A Launcher draws <see cref="Visuals"/>.
/// </summary>
public sealed class CrateDashClient : IDisposable
{
    private readonly NetworkClient _client;
    private readonly ActionStates? _actions;
    private int _move;
    private bool _jump;
    private bool _restart;
    private DriveRequest _lastSent;
    private bool _sentAny;

    /// <summary>Creates the Client's Game.</summary>
    /// <param name="gameOptions">How time is stepped; <see cref="CrateDashHost.DefaultOptions"/> for a Game that is played.</param>
    /// <param name="client">The Client endpoint; it is attached to the new Game, and its owner connects it.</param>
    /// <param name="localInput">True when the Input Service's Actions drive the Hero; false when <see cref="Drive"/> does.</param>
    public CrateDashClient(GameOptions gameOptions, NetworkClient client, bool localInput = true)
    {
        _client = client;
        var systems = new List<SystemDescriptor>(client.Systems)
        {
            new("CrateDash.Client.Send", Phase.FixedUpdate, (_, _) => Send(), isExclusive: true),
        };
        Game = new Game(systems, gameOptions);
        client.Attach(Game);
        if (localInput)
        {
            _actions = Game.Input.Register(Game.World, GeneratedActions.All, BindingSet.Parse(CrateDashBindings.Defaults));
        }
    }

    /// <summary>The Game, for a Platform Layer to run.</summary>
    public Game Game { get; }

    /// <summary>Asks the Server for what a player would: a direction, whether jump is held, and (once) a restart. Used when the Client has no local input.</summary>
    public void Drive(int move, bool jump = false, bool restart = false)
    {
        _move = move;
        _jump = jump;
        _restart |= restart;
    }

    /// <summary>What the Server has told this Client to draw: every replicated <see cref="Visual"/>.</summary>
    public List<Visual> Visuals()
    {
        var world = Game.World;
        var visuals = new List<Visual>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Visual.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                for (var i = 0; i < chunk.Count; i++)
                {
                    visuals.Add(world.Get<Visual>(chunk.Entities[i]));
                }
            }
        }

        return visuals;
    }

    /// <summary>The Hero as the Server last told this Client, or null before the Hero has arrived.</summary>
    public Hero? HeroState()
    {
        var world = Game.World;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Hero.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                if (chunk.Count > 0)
                {
                    return world.Get<Hero>(chunk.Entities[0]);
                }
            }
        }

        return null;
    }

    /// <summary>Releases the Game; the Client endpoint stays with whoever made it.</summary>
    public void Dispose() => Game.Dispose();

    private void Send()
    {
        var move = _move;
        var jump = _jump;
        var restart = _restart;
        _restart = false;
        if (_actions is { } actions)
        {
            move = Math.Sign(actions.Get(Play.Move));
            jump = actions.Get(Play.Jump).Held;
            restart |= actions.Get(Play.Restart).Pressed;
        }

        var request = new DriveRequest { Move = move, Jump = jump ? 1 : 0, Restart = restart ? 1 : 0 };
        if (_sentAny && request.Move == _lastSent.Move && request.Jump == _lastSent.Jump && request.Restart == 0)
        {
            return;
        }

        if (_client.State == NetworkClientState.Joined && _client.Send(request))
        {
            _lastSent = request;
            _sentAny = true;
        }
    }
}
