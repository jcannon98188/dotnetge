using System;

namespace DotNetGE.Rhi;

/// <summary>
/// Records the commands of one compute pass. It is dead after <see cref="End"/>; a pass that failed to begin hands back an inert encoder
/// whose commands are ignored without further reports.
/// </summary>
public sealed class ComputePassEncoder
{
    private readonly CommandEncoder _encoder;
    private readonly bool _inert;
    private readonly BindingState? _bindings;
    private bool _ended;
    private ComputePipelineInfo? _pipeline;
    private ComputePipelineHandle _pipelineHandle;
    private bool _pipelineFailed;

    internal ComputePassEncoder(CommandEncoder encoder, bool inert)
    {
        _encoder = encoder;
        _inert = inert;
        if (encoder.Device.Validating && !inert)
        {
            _bindings = new BindingState(encoder);
        }
    }

    /// <summary>Sets the compute pipeline.</summary>
    public void SetPipeline(ComputePipelineHandle pipeline)
    {
        if (!Enter("setPipeline"))
        {
            return;
        }

        if (_encoder.Device.Validating)
        {
            _pipeline = null;
            _pipelineFailed = true;
            if (!_encoder.Resolve(_encoder.Device.ComputePipelines, pipeline.Value, "setPipeline", out var info))
            {
                return;
            }

            _pipeline = info;
            _pipelineHandle = pipeline;
            _pipelineFailed = false;
        }

        _encoder.Backend.SetPipeline(pipeline);
    }

    /// <summary>Sets the bind group of slot <paramref name="index"/>, with one offset per dynamic binding of its layout.</summary>
    public void SetBindGroup(uint index, BindGroupHandle group, ReadOnlySpan<uint> dynamicOffsets = default)
    {
        if (!Enter("setBindGroup"))
        {
            return;
        }

        if (_bindings is not null && !_bindings.TrySet(index, group, dynamicOffsets, _pipeline?.Layout))
        {
            return;
        }

        _encoder.Backend.SetBindGroup(index, group, dynamicOffsets);
    }

    /// <summary>Dispatches workgroups; each dimension is bounded by the maxComputeWorkgroupsPerDimension limit.</summary>
    public void Dispatch(uint x, uint y = 1, uint z = 1)
    {
        if (!Enter("dispatch"))
        {
            return;
        }

        if (_encoder.Device.Validating && !CheckDispatch(x, y, z))
        {
            return;
        }

        _encoder.Backend.Dispatch(x, y, z);
    }

    /// <summary>Ends the pass. The pass encoder is dead afterwards.</summary>
    public void End()
    {
        if (_inert)
        {
            return;
        }

        if (_encoder.Device.Validating && _ended)
        {
            _encoder.Fail(ValidationError.PassEnded, "end: the compute pass already ended.");
            return;
        }

        _ended = true;
        _encoder.PassEnded();
        _encoder.Backend.EndComputePass();
    }

    private bool Enter(string command)
    {
        if (!_encoder.Device.Validating)
        {
            return true;
        }

        if (_inert)
        {
            return false;
        }

        if (_ended)
        {
            _encoder.Fail(ValidationError.PassEnded, $"{command}: the compute pass already ended.");
            return false;
        }

        return true;
    }

    private bool CheckDispatch(uint x, uint y, uint z)
    {
        if (_pipelineFailed)
        {
            return false;
        }

        if (_pipeline is not { } pipeline)
        {
            _encoder.Fail(ValidationError.PipelineNotSet, "dispatch: no compute pipeline is set.");
            return false;
        }

        if (!_encoder.Device.Backend.IsPipelineReady(_pipelineHandle))
        {
            _encoder.Fail(ValidationError.PipelineNotReady, $"dispatch: the pipeline {_pipelineHandle} is still being created; wait until it is ready.");
            return false;
        }

        if (!_bindings!.CheckAgainst(pipeline.Layout, "dispatch"))
        {
            return false;
        }

        var limit = _encoder.Device.Limits.MaxComputeWorkgroupsPerDimension;
        if (x > limit || y > limit || z > limit)
        {
            _encoder.Fail(ValidationError.DispatchTooLarge, $"dispatch: {x}x{y}x{z} workgroups exceed the maxComputeWorkgroupsPerDimension limit {limit}.");
            return false;
        }

        return true;
    }
}
