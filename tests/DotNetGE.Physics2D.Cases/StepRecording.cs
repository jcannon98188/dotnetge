using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D.Cases;

/// <summary>One body of a recorded scene, as the harness created it in Box2D.</summary>
internal sealed class RecordedBody
{
    public Body2D Body;
    public Pose2D Pose;
}

/// <summary>One shape of a recorded scene.</summary>
internal sealed class RecordedShape
{
    public int Body;
    public Collider2D Collider;
}

/// <summary>One joint of a recorded scene.</summary>
internal sealed class RecordedJoint
{
    public int BodyA;
    public int BodyB;
    public Joint2D Joint;
}

/// <summary>The state Box2D reported for one body after one step.</summary>
internal struct RecordedState
{
    public Vector2 Position;
    public float Cos;
    public float Sin;
    public Vector2 Velocity;
    public float AngularVelocity;
    public bool Awake;
}

/// <summary>One touching contact Box2D reported after one step.</summary>
internal struct RecordedContact
{
    public int ShapeA;
    public int ShapeB;
    public int PointCount;
    public Vector2 Normal;
    public Vector2 Point0;
    public float Separation0;
    public float NormalImpulse0;
    public Vector2 Point1;
    public float Separation1;
    public float NormalImpulse1;
}

/// <summary>One event Box2D reported after one step.</summary>
internal readonly record struct RecordedEvent(ContactEventKind Kind, int ShapeA, int ShapeB);

/// <summary>
/// A scene recorded from Box2D v3.1.1 by <c>eng/oracles/box2d/dump_step.c</c> (the format is described at the top of that file): the full scene description and, step by step,
/// what Box2D reported. The text file is an embedded resource, so the Case needs no random-number parity with the harness.
/// </summary>
internal sealed class StepRecording
{
    private static readonly Dictionary<string, StepRecording> Cache = new(StringComparer.Ordinal);

    public string Name = string.Empty;

    public float Dt;

    public int Steps;

    public PhysicsSettings2D Settings;

    public readonly List<RecordedBody> Bodies = [];

    public readonly List<RecordedShape> Shapes = [];

    public readonly List<RecordedJoint> Joints = [];

    /// <summary>The awake flags after step <c>n</c> are at index <c>n - 1</c>, one character per body.</summary>
    public string[] Awake = [];

    /// <summary>The states of every body at each sampled step.</summary>
    public readonly SortedDictionary<int, RecordedState[]> States = [];

    /// <summary>The touching contacts at each manifold step, sorted by (ShapeA, ShapeB).</summary>
    public readonly SortedDictionary<int, RecordedContact[]> Contacts = [];

    /// <summary>The events of step <c>n</c> are at index <c>n - 1</c>, in Box2D's order.</summary>
    public RecordedEvent[][] Events = [];

    public static StepRecording Load(string scene)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(scene, out var recording))
            {
                recording = Parse(ReadResource("box2d/step-" + scene + ".txt"));
                Cache[scene] = recording;
            }

            return recording;
        }
    }

    public static string ReadResource(string resource)
    {
        using var stream = typeof(StepRecording).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded resource " + resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static StepRecording Parse(string text)
    {
        var r = new StepRecording();
        var lines = text.Split('\n');
        var events = new List<List<RecordedEvent>>();
        var awake = new List<string>();
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i++].TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var t = line.Split(' ');
            switch (t[0])
            {
                case "format":
                    if (t[1] != "1")
                    {
                        throw new InvalidDataException("Unknown step recording format " + t[1]);
                    }

                    break;
                case "oracle":
                    break;
                case "scene":
                    r.Name = t[1];
                    break;
                case "dt":
                    r.Dt = F(t[1]);
                    break;
                case "steps":
                    r.Steps = int.Parse(t[1], CultureInfo.InvariantCulture);
                    for (var s = 0; s < r.Steps; s++)
                    {
                        events.Add([]);
                    }

                    break;
                case "settings":
                    r.Settings = new PhysicsSettings2D
                    {
                        Gravity = new Vector2(F(t[1]), F(t[2])),
                        SubStepCount = I(t[3]),
                        RestitutionThreshold = F(t[4]),
                        MaximumLinearSpeed = F(t[5]),
                        ContactHertz = F(t[6]),
                        ContactDampingRatio = F(t[7]),
                        JointHertz = F(t[8]),
                        JointDampingRatio = F(t[9]),
                        ContactPushMaxVelocity = F(t[10]),
                        EnableSleep = (byte)I(t[11]),
                        EnableContinuous = (byte)I(t[12]),
                    };
                    break;
                case "samples":
                case "manifolds":
                case "bodies":
                case "shapes":
                case "joints":
                    break;
                case "body":
                    r.Bodies.Add(ParseBody(t));
                    break;
                case "shape":
                    r.Shapes.Add(ParseShape(t));
                    break;
                case "joint":
                    r.Joints.Add(ParseJoint(t));
                    break;
                case "event":
                {
                    var step = I(t[1]);
                    var kind = t[2] switch
                    {
                        "cb" => ContactEventKind.BeginContact,
                        "ce" => ContactEventKind.EndContact,
                        "sb" => ContactEventKind.SensorEnter,
                        "se" => ContactEventKind.SensorExit,
                        _ => throw new InvalidDataException("Unknown event kind " + t[2]),
                    };
                    events[step - 1].Add(new RecordedEvent(kind, I(t[3]), I(t[4])));
                    break;
                }

                case "awake":
                    awake.Add(t[2]);
                    break;
                case "state":
                {
                    var step = I(t[1]);
                    var states = new RecordedState[r.Bodies.Count];
                    for (var b = 0; b < states.Length; b++)
                    {
                        var s = lines[i++].TrimEnd('\r').Split(' ');
                        states[I(s[1])] = new RecordedState
                        {
                            Position = new Vector2(F(s[2]), F(s[3])),
                            Cos = F(s[4]),
                            Sin = F(s[5]),
                            Velocity = new Vector2(F(s[6]), F(s[7])),
                            AngularVelocity = F(s[8]),
                            Awake = s[9] == "1",
                        };
                    }

                    r.States[step] = states;
                    break;
                }

                case "contacts":
                {
                    var step = I(t[1]);
                    var contacts = new RecordedContact[I(t[2])];
                    for (var c = 0; c < contacts.Length; c++)
                    {
                        var s = lines[i++].TrimEnd('\r').Split(' ');
                        var contact = new RecordedContact
                        {
                            ShapeA = I(s[1]),
                            ShapeB = I(s[2]),
                            PointCount = I(s[3]),
                            Normal = new Vector2(F(s[4]), F(s[5])),
                        };
                        if (contact.PointCount > 0)
                        {
                            contact.Point0 = new Vector2(F(s[6]), F(s[7]));
                            contact.Separation0 = F(s[8]);
                            contact.NormalImpulse0 = F(s[9]);
                        }

                        if (contact.PointCount > 1)
                        {
                            contact.Point1 = new Vector2(F(s[10]), F(s[11]));
                            contact.Separation1 = F(s[12]);
                            contact.NormalImpulse1 = F(s[13]);
                        }

                        contacts[c] = contact;
                    }

                    r.Contacts[step] = contacts;
                    break;
                }

                case "end":
                    break;
                default:
                    throw new InvalidDataException("Unknown step recording record " + t[0]);
            }
        }

        r.Awake = [.. awake];
        r.Events = new RecordedEvent[events.Count][];
        for (var s = 0; s < events.Count; s++)
        {
            r.Events[s] = [.. events[s]];
        }

        return r;
    }

    private static RecordedBody ParseBody(string[] t) => new()
    {
        Body = new Body2D
        {
            Type = (BodyType)I(t[1]),
            Flags = (BodyFlags)I(t[2]),
            LinearVelocity = new Vector2(F(t[7]), F(t[8])),
            AngularVelocity = F(t[9]),
            LinearDamping = F(t[10]),
            AngularDamping = F(t[11]),
            GravityScale = F(t[12]),
            SleepThreshold = F(t[13]),
        },
        Pose = new Pose2D { Position = new Vector2(F(t[3]), F(t[4])), Cos = F(t[5]), Sin = F(t[6]) },
    };

    private static RecordedShape ParseShape(string[] t)
    {
        var c = new Collider2D
        {
            Shape = (ColliderShape2D)I(t[2]),
            Flags = (ColliderFlags)I(t[3]),
            Count = I(t[4]),
            Radius = F(t[5]),
            Density = F(t[6]),
            Material = new PhysicsMaterial(F(t[7]), F(t[8]), F(t[9])),
            Filter = new CollisionFilter(ulong.Parse(t[10], CultureInfo.InvariantCulture), ulong.Parse(t[11], CultureInfo.InvariantCulture), I(t[12])),
        };
        var n = I(t[13]);
        for (var p = 0; p < n; p++)
        {
            c.Points[p] = new Vector2(F(t[14 + (2 * p)]), F(t[15 + (2 * p)]));
        }

        return new RecordedShape { Body = I(t[1]), Collider = c };
    }

    private static RecordedJoint ParseJoint(string[] t) => new()
    {
        BodyA = I(t[3]),
        BodyB = I(t[4]),
        Joint = new Joint2D
        {
            Kind = (JointKind2D)I(t[1]),
            Flags = (JointFlags2D)I(t[2]),
            LocalAnchorA = new Vector2(F(t[5]), F(t[6])),
            LocalAnchorB = new Vector2(F(t[7]), F(t[8])),
            LocalAxisA = new Vector2(F(t[9]), F(t[10])),
            ReferenceAngle = F(t[11]),
            Length = F(t[12]),
            Lower = F(t[13]),
            Upper = F(t[14]),
            Hertz = F(t[15]),
            DampingRatio = F(t[16]),
            AngularHertz = F(t[17]),
            AngularDampingRatio = F(t[18]),
            MotorSpeed = F(t[19]),
            MaxMotorForce = F(t[20]),
            Target = new Vector2(F(t[21]), F(t[22])),
            MaxForce = F(t[23]),
            LinearOffset = new Vector2(F(t[24]), F(t[25])),
            AngularOffset = F(t[26]),
            MaxTorque = F(t[27]),
            CorrectionFactor = F(t[28]),
        },
    };

    private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static int I(string s) => int.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture);
}

/// <summary>The named tolerances of this suite, read from the embedded <c>tolerances.json</c> (portable: no file system).</summary>
internal static class Tolerances
{
    private static Dictionary<string, double>? s_values;

    public static double Get(string name)
    {
        lock (typeof(Tolerances))
        {
            if (s_values is null)
            {
                var values = new Dictionary<string, double>(StringComparer.Ordinal);
                using var doc = JsonDocument.Parse(StepRecording.ReadResource("tolerances.json"));
                foreach (var entry in doc.RootElement.GetProperty("tolerances").EnumerateObject())
                {
                    values[entry.Name] = entry.Value.GetProperty("value").GetDouble();
                }

                s_values = values;
            }

            return s_values.TryGetValue(name, out var value) ? value : throw new InvalidOperationException("No tolerance named '" + name + "' in tolerances.json.");
        }
    }

    public static float GetF(string name) => (float)Get(name);
}
