using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>The bind groups set so far in one pass, and the checks that tie them to the pipeline layout (shared by render and compute passes).</summary>
internal sealed class BindingState
{
    private readonly CommandEncoder _encoder;
    private readonly BindGroupInfo?[] _groups;

    public BindingState(CommandEncoder encoder)
    {
        _encoder = encoder;
        _groups = new BindGroupInfo?[encoder.Device.Limits.MaxBindGroups];
    }

    /// <summary>Validates and remembers a bind group for <paramref name="index"/>. <paramref name="layout"/> is the current pipeline's layout, if one is set.</summary>
    public bool TrySet(uint index, BindGroupHandle handle, ReadOnlySpan<uint> dynamicOffsets, PipelineLayoutInfo? layout)
    {
        var device = _encoder.Device;
        var limits = device.Limits;
        if (index >= limits.MaxBindGroups)
        {
            _encoder.Fail(ValidationError.BindGroupIndexOutOfRange, $"setBindGroup: index {index} is at or above the maxBindGroups limit {limits.MaxBindGroups}.");
            return false;
        }

        if (layout is not null && index >= layout.Layouts.Count)
        {
            _encoder.Fail(ValidationError.BindGroupIndexOutOfRange, $"setBindGroup: index {index} is beyond the {layout.Layouts.Count} bind group(s) of the pipeline layout.");
            return false;
        }

        if (!_encoder.Resolve(device.BindGroups, handle.Value, "setBindGroup", out var info))
        {
            return false;
        }

        var dynamic = new List<BindGroupLayoutEntry>();
        foreach (var entry in info.Layout.Entries)
        {
            if (entry.HasDynamicOffset)
            {
                dynamic.Add(entry);
            }
        }

        if (dynamic.Count != dynamicOffsets.Length)
        {
            _encoder.Fail(ValidationError.DynamicOffsetCountMismatch, $"setBindGroup: the group's layout has {dynamic.Count} dynamic binding(s) but {dynamicOffsets.Length} offset(s) were given.");
            return false;
        }

        dynamic.Sort((a, b) => a.Binding.CompareTo(b.Binding));
        for (var i = 0; i < dynamic.Count; i++)
        {
            if (!CheckDynamicOffset(info, dynamic[i], dynamicOffsets[i]))
            {
                return false;
            }
        }

        _groups[index] = info;
        return true;
    }

    /// <summary>Checks that every bind group slot of the pipeline layout is set and compatible.</summary>
    public bool CheckAgainst(PipelineLayoutInfo layout, string command)
    {
        for (var i = 0; i < layout.Layouts.Count; i++)
        {
            var set = _groups[i];
            if (set is null)
            {
                _encoder.Fail(ValidationError.BindGroupNotSet, $"{command}: bind group {i} of the pipeline layout was never set.");
                return false;
            }

            if (!Device.LayoutsCompatible(layout.Layouts[i], set.Layout))
            {
                _encoder.Fail(ValidationError.BindGroupIncompatibleWithPipeline, $"{command}: the bind group set at {i} has a layout that does not match the pipeline layout's group {i}.");
                return false;
            }
        }

        return true;
    }

    private bool CheckDynamicOffset(BindGroupInfo group, BindGroupLayoutEntry slot, uint offset)
    {
        var device = _encoder.Device;
        var limits = device.Limits;
        var alignment = Device.IsStorageBinding(slot.Kind) ? limits.MinStorageBufferOffsetAlignment : limits.MinUniformBufferOffsetAlignment;
        if (offset % alignment != 0)
        {
            _encoder.Fail(ValidationError.DynamicOffsetMisaligned, $"setBindGroup: the dynamic offset {offset} of binding {slot.Binding} is not a multiple of {alignment}.");
            return false;
        }

        foreach (var entry in group.Descriptor.Entries)
        {
            if (entry.Binding != slot.Binding)
            {
                continue;
            }

            HandleState state;
            BufferDescriptor? buffer;
            lock (device.Gate)
            {
                state = device.Buffers.Find(entry.Buffer.Value, out buffer);
            }

            if (state is HandleState.Live or HandleState.Destroyed && buffer is not null)
            {
                var size = entry.Size == 0 ? buffer.Size - entry.Offset : entry.Size;
                if (entry.Offset + offset + size > buffer.Size)
                {
                    _encoder.Fail(ValidationError.BindingOutOfBounds, $"setBindGroup: binding {slot.Binding} with dynamic offset {offset} reaches {entry.Offset + offset + size} bytes into a {buffer.Size}-byte buffer.");
                    return false;
                }
            }
        }

        return true;
    }
}
