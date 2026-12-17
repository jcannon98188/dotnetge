using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Core.Cases;

/// <summary>
/// Generated Systems that take Resources, Events and Services (ADR 0034). They live in the Render Phase, which the other generated Systems of this assembly
/// use only for <see cref="ChangeTrackingSystems"/>, and every Service they take is optional, so a Case that runs the Render Phase of
/// <c>GeneratedSystems.All</c> on a World without Services is not disturbed.
/// </summary>
public static class StoreSystems
{
    /// <summary>Sends two Hits a Frame.</summary>
    [System(Phase.Render)]
    public static void Announce(EventWriter<Hit> hits)
    {
        hits.Send(new Hit { Amount = 3, Source = 1 });
        hits.Send(new Hit { Amount = 4, Source = 1 });
    }

    /// <summary>Adds every Hit it has not seen to the Score.</summary>
    [System(Phase.Render)]
    [After("DotNetGE.Core.Cases.StoreSystems.Announce")]
    public static void Tally(EventReader<Hit> hits, ref Score score)
    {
        foreach (var hit in hits)
        {
            score.Points += hit.Amount;
            score.Hits++;
        }
    }

    /// <summary>A second reader of the same Hits: each reader sees every Event once, whatever the other does. It takes the Ledger exclusively when there is one.</summary>
    [System(Phase.Render)]
    [After("DotNetGE.Core.Cases.StoreSystems.Announce")]
    public static void Audit(EventReader<Hit> hits, ref Ledger? ledger)
    {
        foreach (var hit in hits)
        {
            if (ledger is not null)
            {
                ledger.Total += hit.Amount;
                ledger.Calls++;
            }
        }
    }

    /// <summary>Reads the Score and mixes it through the Mixer when there is one. It runs after Tally because it reads what Tally writes.</summary>
    [System(Phase.Render)]
    [After("DotNetGE.Core.Cases.StoreSystems.Tally")]
    public static void Observe(in Score score, in Mixer? mixer, ref ChannelA channel)
    {
        channel.Value = mixer is null ? score.Points : mixer.Mix(score.Points);
    }
}
