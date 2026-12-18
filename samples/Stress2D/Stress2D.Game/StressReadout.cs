using System;
using System.Collections.Generic;
using System.Globalization;

namespace Stress2D;

/// <summary>What the demo is carrying right now, for its counter.</summary>
/// <param name="Step">The index of the step the ladder is on.</param>
/// <param name="StepCount">How many steps the ladder has.</param>
/// <param name="Sprites">Sprites that exist.</param>
/// <param name="Particles">Live Particles the step has Emitters running for.</param>
/// <param name="Bodies">Physics bodies that exist.</param>
/// <param name="Settled">False while the step is still putting its Entities into the World.</param>
/// <param name="Finished">True once the last step has had its time.</param>
public readonly record struct StressCounts(int Step, int StepCount, int Sprites, int Particles, int Bodies, bool Settled, bool Finished);

/// <summary>What the counter says about the target, as a value for the picture to colour the line by.</summary>
public enum ReadoutOutcome
{
    /// <summary>The ladder is not done, so there is nothing to say.</summary>
    None,

    /// <summary>The step that carries the target held the budget.</summary>
    Met,

    /// <summary>The step that carries the target was over the budget.</summary>
    NotMet,

    /// <summary>The run ended before the step that carries the target.</summary>
    NotReached,
}

/// <summary>
/// The on-screen counter of the demo (ADR 0045), as text: the Entity count, the Particle count and the body count, the frame time against the budget and when it breaks, the step of the ladder, and, once the ladder is
/// done, whether the target was met. It is written into the same four lines every frame and allocates nothing, so showing it costs the demo's frame no collection; the Presentation draws the characters with its own font
/// of 3 by 5 pixels (<c>Stress2D.Presentation.StressFont</c>), which has exactly the characters this text uses.
/// </summary>
public sealed class StressReadout
{
    /// <summary>How many lines the counter has.</summary>
    public const int LineCount = 4;

    /// <summary>The most characters a line holds.</summary>
    public const int Columns = 64;

    private readonly char[][] _lines;
    private readonly int[] _lengths = new int[LineCount];

    /// <summary>Makes an empty counter.</summary>
    public StressReadout()
    {
        _lines = new char[LineCount][];
        for (var i = 0; i < LineCount; i++)
        {
            _lines[i] = new char[Columns];
        }
    }

    /// <summary>True when the frame time on the second line is over the budget as of the last <see cref="Update"/>.</summary>
    public bool FrameOver { get; private set; }

    /// <summary>What the fourth line says about the target as of the last <see cref="Update"/>.</summary>
    public ReadoutOutcome Outcome { get; private set; }

    /// <summary>The text of line <paramref name="index"/>; empty when there is nothing to say on it.</summary>
    public ReadOnlySpan<char> Line(int index) => new(_lines[index], 0, _lengths[index]);

    /// <summary>Rewrites the lines for the frame just measured.</summary>
    /// <param name="counts">What the demo carries.</param>
    /// <param name="meter">The frame times.</param>
    /// <param name="steps">The steps of the ladder (for the sprite count a broken budget is reported at).</param>
    /// <param name="target">The target.</param>
    public void Update(in StressCounts counts, FrameBudget meter, IReadOnlyList<StressStep> steps, in StressTarget target)
    {
        ArgumentNullException.ThrowIfNull(meter);
        ArgumentNullException.ThrowIfNull(steps);
        var line = Begin(0);
        line.Append("SPRITES ");
        line.Append(counts.Sprites);
        line.Append("  PARTICLES ");
        line.Append(counts.Particles);
        line.Append("  BODIES ");
        line.Append(counts.Bodies);
        _lengths[0] = line.Length;

        line = Begin(1);
        line.Append("FRAME ");
        line.AppendTenths(meter.SmoothedMs);
        line.Append(" MS  BUDGET ");
        line.AppendTenths(meter.BudgetMs);
        line.Append(" MS  ");
        line.Append(meter.Over ? "OVER" : "OK");
        _lengths[1] = line.Length;
        FrameOver = meter.Over;

        line = Begin(2);
        line.Append("STEP ");
        line.Append(Math.Min(counts.Step + 1, counts.StepCount));
        line.Append('/');
        line.Append(counts.StepCount);
        var broke = meter.BrokeAtStep;
        if (broke >= 0)
        {
            line.Append("  BROKE AT ");
            line.Append(steps[broke].Sprites);
            line.Append(" SPRITES");
        }
        else
        {
            line.Append(counts.Settled ? "  HOLDING" : "  FILLING");
        }

        _lengths[2] = line.Length;

        line = Begin(3);
        if (counts.Finished)
        {
            var outcome = meter.Evaluate(target, steps);
            line.Append("TARGET ");
            line.Append(target.Sprites);
            line.Append(" SPRITES AT ");
            line.AppendTenths(target.BudgetMs);
            line.Append(" MS  ");
            line.Append(!outcome.Reached ? "NOT REACHED" : outcome.Met ? "MET" : "NOT MET");
            Outcome = !outcome.Reached ? ReadoutOutcome.NotReached : outcome.Met ? ReadoutOutcome.Met : ReadoutOutcome.NotMet;
        }
        else
        {
            Outcome = ReadoutOutcome.None;
        }

        _lengths[3] = line.Length;
    }

    private LineWriter Begin(int index) => new(_lines[index]);

    private ref struct LineWriter
    {
        private readonly Span<char> _buffer;

        public LineWriter(Span<char> buffer)
        {
            _buffer = buffer;
            Length = 0;
        }

        public int Length { get; private set; }

        public void Append(string text)
        {
            var room = _buffer.Length - Length;
            var count = Math.Min(text.Length, room);
            text.AsSpan(0, count).CopyTo(_buffer[Length..]);
            Length += count;
        }

        public void Append(char c)
        {
            if (Length < _buffer.Length)
            {
                _buffer[Length++] = c;
            }
        }

        public void Append(int value)
        {
            if (value.TryFormat(_buffer[Length..], out var written, default, CultureInfo.InvariantCulture))
            {
                Length += written;
            }
        }

        /// <summary>A time in milliseconds to a tenth, without formatting a floating point number (so it prints the same on every runtime).</summary>
        public void AppendTenths(double value)
        {
            var tenths = (int)Math.Round(Math.Clamp(value, 0.0, 99999.0) * 10.0, MidpointRounding.AwayFromZero);
            Append(tenths / 10);
            Append('.');
            Append((char)('0' + (tenths % 10)));
        }
    }
}
