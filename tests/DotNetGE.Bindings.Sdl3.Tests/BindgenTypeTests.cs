using System;
using System.Collections.Generic;
using DotNetGE.Tools.Bindgen;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.Sdl3.Tests;

/// <summary>The generator turns C enums, structs and unions into blittable C# with the C layout, and says what that layout is.</summary>
[TestClass]
public sealed class BindgenTypeTests
{
    private const string Header = """
        typedef Uint32 SDL_WindowID;
        typedef Uint16 SDL_Keymod;

        typedef enum SDL_Scancode
        {
            SDL_SCANCODE_UNKNOWN = 0,
            SDL_SCANCODE_A = 4,
            SDL_SCANCODE_B = 5,
            SDL_SCANCODE_LAST = (SDL_SCANCODE_B + 0x10),
            SDL_SCANCODE_ALIAS = SDL_SCANCODE_A,
        } SDL_Scancode;

        typedef enum SDL_DisplayOrientation
        {
            SDL_ORIENTATION_UNKNOWN,
            SDL_ORIENTATION_LANDSCAPE,
            SDL_ORIENTATION_LANDSCAPE_FLIPPED,
        } SDL_DisplayOrientation;

        typedef struct SDL_KeyboardEvent
        {
            Uint32 type;
            Uint32 reserved;
            Uint64 timestamp;
            SDL_WindowID windowID;
            SDL_Scancode scancode;
            SDL_Keymod mod;
            bool down;
            bool repeat;
        } SDL_KeyboardEvent;

        typedef struct SDL_TextInputEvent
        {
            Uint32 type;
            const char *text;
        } SDL_TextInputEvent;

        typedef union SDL_Event
        {
            Uint32 type;
            SDL_KeyboardEvent key;
            SDL_TextInputEvent text;
            Uint8 padding[128];
        } SDL_Event;

        typedef struct SDL_Window SDL_Window;
        extern SDL_DECLSPEC bool SDLCALL SDL_PollEvent(SDL_Event *event);
        extern SDL_DECLSPEC SDL_DisplayOrientation SDLCALL SDL_GetOrientation(SDL_Window *window);
        """;

    private static GeneratedOutput Output() =>
        Gen.Run(Header, c => c with { Functions = ["SDL_PollEvent", "SDL_GetOrientation"], Types = ["SDL_KeyboardEvent", "SDL_TextInputEvent", "SDL_Event"] });

    [TestMethod]
    public void An_enum_keeps_its_names_and_explicit_values_and_continues_counting()
    {
        var types = Output().Types;

        StringAssert.Contains(types, "public enum SDL_Scancode : uint");
        StringAssert.Contains(types, "SDL_SCANCODE_A = 4,");
        StringAssert.Contains(types, "SDL_ORIENTATION_LANDSCAPE = 1,");
        StringAssert.Contains(types, "SDL_ORIENTATION_LANDSCAPE_FLIPPED = 2,");
    }

    [TestMethod]
    public void An_enum_value_may_be_an_expression_over_other_members()
    {
        var types = Output().Types;

        StringAssert.Contains(types, "SDL_SCANCODE_LAST = 21,");
        StringAssert.Contains(types, "SDL_SCANCODE_ALIAS = 4,");
    }

    [TestMethod]
    public void A_struct_is_sequential_with_blittable_fields_and_bool_as_a_byte()
    {
        var types = Output().Types;

        StringAssert.Contains(types, "[StructLayout(LayoutKind.Sequential)]\npublic unsafe struct SDL_KeyboardEvent");
        StringAssert.Contains(types, "public ulong timestamp;");
        StringAssert.Contains(types, "public SDL_Scancode scancode;");
        StringAssert.Contains(types, "public ushort mod;");
        StringAssert.Contains(types, "public byte down;");
        StringAssert.Contains(types, "public byte* text;");
    }

    [TestMethod]
    public void A_union_overlays_its_members_at_offset_zero_with_a_fixed_buffer_for_the_padding()
    {
        var types = Output().Types;

        StringAssert.Contains(types, "[StructLayout(LayoutKind.Explicit, Size = 128)]\npublic unsafe struct SDL_Event");
        StringAssert.Contains(types, "[FieldOffset(0)] public SDL_KeyboardEvent key;");
        StringAssert.Contains(types, "[FieldOffset(0)] public fixed byte padding[128];");
    }

    [TestMethod]
    public void A_union_can_be_cut_down_to_the_listed_members()
    {
        var types = Gen.Run(Header, c => c with { Functions = ["SDL_PollEvent"], Types = ["SDL_Event"], UnionMembers = new Dictionary<string, IReadOnlyList<string>> { ["SDL_Event"] = ["type", "key", "padding"] } }).Types;

        Assert.IsFalse(types.Contains("SDL_TextInputEvent text;", StringComparison.Ordinal));
        StringAssert.Contains(types, "public SDL_KeyboardEvent key;");
    }

    [TestMethod]
    public void The_layout_table_has_the_C_size_and_offsets_with_natural_alignment_padding()
    {
        var layout = Output().Layout;

        // type 0, reserved 4, timestamp 8, windowID 16, scancode 20, mod 24, down 26, repeat 27: size 32.
        StringAssert.Contains(layout, "Check(failures, \"SDL_KeyboardEvent\", sizeof(SDL_KeyboardEvent), 32);");
        StringAssert.Contains(layout, "Check(failures, \"SDL_KeyboardEvent.timestamp\", (int)((byte*)&value.timestamp - (byte*)&value), 8);");
        StringAssert.Contains(layout, "Check(failures, \"SDL_KeyboardEvent.mod\", (int)((byte*)&value.mod - (byte*)&value), 24);");
        StringAssert.Contains(layout, "Check(failures, \"SDL_KeyboardEvent.repeat\", (int)((byte*)&value.repeat - (byte*)&value), 27);");
        StringAssert.Contains(layout, "Check(failures, \"SDL_TextInputEvent\", sizeof(SDL_TextInputEvent), 16);");
        StringAssert.Contains(layout, "Check(failures, \"SDL_Event\", sizeof(SDL_Event), 128);");
    }

    [TestMethod]
    public void A_struct_with_a_field_the_generator_cannot_read_fails_loudly_with_its_name()
    {
        const string bad = """
            typedef struct SDL_Odd
            {
                int flags : 3;
            } SDL_Odd;
            """;

        var error = Assert.ThrowsExactly<BindgenException>(() => Gen.Run(bad, c => c with { Types = ["SDL_Odd"] }));

        StringAssert.Contains(error.Message, "SDL_Odd");
    }

    [TestMethod]
    public void A_type_no_header_declares_fails_loudly_with_the_function_that_uses_it()
    {
        const string bad = "extern SDL_DECLSPEC void SDLCALL SDL_Use(SDL_Mystery *thing);";

        var error = Assert.ThrowsExactly<BindgenException>(() => Gen.Run(bad, c => c with { Functions = ["SDL_Use"] }));

        StringAssert.Contains(error.Message, "SDL_Mystery");
        StringAssert.Contains(error.Message, "SDL_Use");
    }

    [TestMethod]
    public void A_type_override_stands_in_for_a_typedef_whose_header_is_not_read()
    {
        const string header = """
            typedef struct SDL_Touch
            {
                SDL_FingerID finger;
            } SDL_Touch;
            """;

        var types = Gen.Run(header, c => c with { Types = ["SDL_Touch"], TypeOverrides = new Dictionary<string, string> { ["SDL_FingerID"] = "ulong" } }).Types;

        StringAssert.Contains(types, "public ulong finger;");
    }
}
