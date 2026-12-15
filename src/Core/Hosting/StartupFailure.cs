using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotNetGE.Hosting;

/// <summary>The short named cause of a Start-up Failure or of a lost device (ADR 0022).</summary>
public enum ReasonCode
{
    /// <summary><c>no-gpu-api</c>: no WebGPU, Vulkan loader or D3D12.</summary>
    NoGpuApi = 0,

    /// <summary><c>no-suitable-adapter</c>: the machine lists no adapter at all.</summary>
    NoSuitableAdapter = 1,

    /// <summary><c>feature-missing</c>: every adapter lacks a required Feature; the detail lists the Features.</summary>
    FeatureMissing = 2,

    /// <summary><c>limit-too-low</c>: every adapter's limit is below a declared minimum; the detail lists each Limit with its required and actual values.</summary>
    LimitTooLow = 3,

    /// <summary><c>device-lost</c>: the Device was lost. It is fatal in V1.</summary>
    DeviceLost = 4,

    /// <summary><c>version-mismatch</c>: the Platform Layer interface or the browser protocol is not the version this build speaks.</summary>
    VersionMismatch = 5,

    /// <summary><c>boot-failed</c>: anything else before the first Frame, such as the runtime failing to load.</summary>
    BootFailed = 6,
}

/// <summary>The names of <see cref="ReasonCode"/>s as every layer shows and logs them.</summary>
public static class ReasonCodeNames
{
    /// <summary>The kebab-case name of <paramref name="code"/>, such as <c>feature-missing</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> is not a value of the enum.</exception>
    public static string ToName(this ReasonCode code) => code switch
    {
        ReasonCode.NoGpuApi => "no-gpu-api",
        ReasonCode.NoSuitableAdapter => "no-suitable-adapter",
        ReasonCode.FeatureMissing => "feature-missing",
        ReasonCode.LimitTooLow => "limit-too-low",
        ReasonCode.DeviceLost => "device-lost",
        ReasonCode.VersionMismatch => "version-mismatch",
        ReasonCode.BootFailed => "boot-failed",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Not a Reason Code."),
    };
}

/// <summary>A Limit that an adapter does not meet: its WebGPU name and the required and actual values.</summary>
/// <param name="Name">The WebGPU name, such as <c>maxStorageBuffersPerShaderStage</c>.</param>
/// <param name="Required">The value the Requirements declared.</param>
/// <param name="Actual">The adapter's value.</param>
public readonly record struct LimitShortfall(string Name, ulong Required, ulong Actual);

/// <summary>
/// A Start-up Failure (ADR 0022): the Game cannot start because the platform or GPU cannot meet what it needs. It carries a <see cref="ReasonCode"/>
/// and structured detail, and it is what each layer shows in its own way (the browser Shim's screen, the desktop message box, the headless
/// exception) and what a Launcher handler receives. It happens before the first Frame, so no Game code has run.
/// </summary>
public sealed class StartupFailure
{
    /// <summary>Creates a failure. Prefer the named factories.</summary>
    public StartupFailure(
        ReasonCode code,
        string? detail = null,
        IReadOnlyList<string>? missingFeatures = null,
        IReadOnlyList<LimitShortfall>? limitShortfalls = null)
    {
        Code = code;
        Detail = detail;
        MissingFeatures = missingFeatures ?? [];
        LimitShortfalls = limitShortfalls ?? [];
    }

    /// <summary>The Reason Code.</summary>
    public ReasonCode Code { get; }

    /// <summary>Free-form detail for the log and the failure screen, or null.</summary>
    public string? Detail { get; }

    /// <summary>The kebab-case names of the Features the adapter lacks, for <see cref="ReasonCode.FeatureMissing"/>.</summary>
    public IReadOnlyList<string> MissingFeatures { get; }

    /// <summary>Each Limit below its declared minimum, with required and actual values, for <see cref="ReasonCode.LimitTooLow"/>.</summary>
    public IReadOnlyList<LimitShortfall> LimitShortfalls { get; }

    /// <summary>No graphics API is available.</summary>
    public static StartupFailure NoGpuApi(string? detail = null) => new(ReasonCode.NoGpuApi, detail);

    /// <summary>The machine lists no adapter.</summary>
    public static StartupFailure NoSuitableAdapter(string? detail = null) => new(ReasonCode.NoSuitableAdapter, detail);

    /// <summary>Every adapter lacks the named required Features.</summary>
    public static StartupFailure FeatureMissing(IReadOnlyList<string> missingFeatures, IReadOnlyList<LimitShortfall>? limitShortfalls = null, string? detail = null) =>
        new(ReasonCode.FeatureMissing, detail, missingFeatures, limitShortfalls);

    /// <summary>Every adapter is below the declared minimum of the named Limits.</summary>
    public static StartupFailure LimitTooLow(IReadOnlyList<LimitShortfall> limitShortfalls, string? detail = null) =>
        new(ReasonCode.LimitTooLow, detail, null, limitShortfalls);

    /// <summary>The Device was lost.</summary>
    public static StartupFailure DeviceLost(string? detail = null) => new(ReasonCode.DeviceLost, detail);

    /// <summary>A version this build speaks differs from the one it met.</summary>
    public static StartupFailure VersionMismatch(string what, int expected, int actual) =>
        new(ReasonCode.VersionMismatch, string.Create(CultureInfo.InvariantCulture, $"{what}: this build speaks version {expected}, found version {actual}."));

    /// <summary>Anything else that stopped the start before the first Frame.</summary>
    public static StartupFailure BootFailed(string? detail = null) => new(ReasonCode.BootFailed, detail);

    /// <summary>A one-paragraph description naming the Reason Code and the detail, for the log, a message box and the exception message.</summary>
    public string Describe()
    {
        var text = new StringBuilder("The game cannot start (").Append(Code.ToName()).Append(')');
        if (Detail is not null)
        {
            text.Append(": ").Append(Detail);
        }

        if (MissingFeatures.Count > 0)
        {
            text.Append(". Missing Features: ").Append(string.Join(", ", MissingFeatures));
        }

        if (LimitShortfalls.Count > 0)
        {
            text.Append(". Limits too low: ");
            for (var i = 0; i < LimitShortfalls.Count; i++)
            {
                var shortfall = LimitShortfalls[i];
                text.Append(i == 0 ? string.Empty : ", ")
                    .Append(shortfall.Name).Append(" (required ").Append(shortfall.Required.ToString(CultureInfo.InvariantCulture))
                    .Append(", actual ").Append(shortfall.Actual.ToString(CultureInfo.InvariantCulture)).Append(')');
            }
        }

        return text.Append('.').ToString();
    }
}

/// <summary>Thrown by the headless layer, and by anything that has no screen to show a failure on, when the Game cannot start (ADR 0022).</summary>
public sealed class StartupFailedException : Exception
{
    /// <summary>Creates the exception for <paramref name="failure"/>.</summary>
    public StartupFailedException(StartupFailure failure)
        : base((failure ?? throw new ArgumentNullException(nameof(failure))).Describe()) => Failure = failure;

    /// <summary>The failure, with its Reason Code and detail.</summary>
    public StartupFailure Failure { get; }

    /// <summary>The Reason Code.</summary>
    public ReasonCode Code => Failure.Code;
}

/// <summary>
/// The Platform Layer's one start-up presenter (ADR 0022, ADR 0016): it shows a <see cref="StartupFailure"/> in the layer's own way when no Game is
/// running yet, outside the Frame data flow. The browser Shim renders its plain screen, the desktop layer a native message box
/// (<c>SDL_ShowSimpleMessageBox</c> works without a window), mobile layers the OS alert. A layer without one reports by throwing
/// <see cref="StartupFailedException"/>, which is what the headless layer does.
/// </summary>
[UnstableApi]
public interface IStartupPresenter
{
    /// <summary>Shows <paramref name="failure"/>. The desktop presenter also logs to stderr; the Launcher then exits non-zero.</summary>
    void Present(StartupFailure failure);
}

/// <summary>Reports Start-up Failures through whichever layer is running, and the version check that comes before everything else.</summary>
[UnstableApi]
public static class StartupPresenter
{
    /// <summary>Shows <paramref name="failure"/> through <paramref name="layer"/>'s <see cref="IStartupPresenter"/>, or throws <see cref="StartupFailedException"/> when the layer has none.</summary>
    /// <exception cref="StartupFailedException">The layer has no presenter.</exception>
    public static void Present(IPlatformLayer layer, StartupFailure failure)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(failure);
        if (layer is IStartupPresenter presenter)
        {
            presenter.Present(failure);
            return;
        }

        throw new StartupFailedException(failure);
    }

    /// <summary>Checks that <paramref name="layer"/> was written against the Platform Layer interface this build speaks.</summary>
    /// <exception cref="StartupFailedException">The versions differ: <see cref="ReasonCode.VersionMismatch"/>.</exception>
    public static void VerifyInterfaceVersion(IPlatformLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (layer.InterfaceVersion != PlatformInterface.Version)
        {
            throw new StartupFailedException(StartupFailure.VersionMismatch("Platform Layer interface", PlatformInterface.Version, layer.InterfaceVersion));
        }
    }
}
