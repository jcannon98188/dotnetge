using System;
using System.Collections.Generic;
using DotNetGE.Tools.Bindgen;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.Sdl3.Tests;

/// <summary>The generator turns C function declarations into function-pointer calls with blittable signatures.</summary>
[TestClass]
public sealed class BindgenFunctionTests
{
    private const string Header = """
        #ifndef SDL_video_h_
        #define SDL_video_h_
        #ifdef __cplusplus
        extern "C" {
        #endif
        typedef Uint32 SDL_InitFlags;
        typedef Uint32 SDL_WindowID;
        typedef struct SDL_Window SDL_Window;

        /** Initialises SDL. */
        extern SDL_DECLSPEC bool SDLCALL SDL_Init(SDL_InitFlags flags);

        extern SDL_DECLSPEC SDL_Window * SDLCALL SDL_CreateWindow(const char *title, int w, int h, Uint64 flags);

        extern SDL_DECLSPEC bool SDLCALL SDL_GetWindowSize(SDL_Window *window, int *w, int *h);

        extern SDL_DECLSPEC SDL_WindowID SDLCALL SDL_GetWindowID(SDL_Window *window);

        extern SDL_DECLSPEC void SDLCALL SDL_Quit(void);

        extern SDL_DECLSPEC void SDLCALL SDL_NotWanted(int x);
        #ifdef __cplusplus
        }
        #endif
        #endif
        """;

    private static string Functions() => Gen.Run(Header, c => c with { Functions = ["SDL_Init", "SDL_CreateWindow", "SDL_GetWindowSize", "SDL_GetWindowID", "SDL_Quit"] }).Functions;

    [TestMethod]
    public void A_function_taking_a_typedef_of_a_primitive_is_declared_with_the_primitive()
    {
        StringAssert.Contains(Functions(), "public static byte SDL_Init(uint flags)");
    }

    [TestMethod]
    public void Pointers_to_opaque_types_and_const_char_become_typed_pointers()
    {
        var text = Functions();

        StringAssert.Contains(text, "public static SDL_Window* SDL_CreateWindow(byte* title, int w, int h, ulong flags)");
        StringAssert.Contains(text, "public static byte SDL_GetWindowSize(SDL_Window* window, int* w, int* h)");
    }

    [TestMethod]
    public void A_void_parameter_list_is_empty_and_a_typedef_return_type_is_resolved()
    {
        var text = Functions();

        StringAssert.Contains(text, "public static void SDL_Quit()");
        StringAssert.Contains(text, "public static uint SDL_GetWindowID(SDL_Window* window)");
    }

    [TestMethod]
    public void Only_the_listed_functions_are_bound()
    {
        Assert.IsFalse(Functions().Contains("SDL_NotWanted", StringComparison.Ordinal));
    }

    [TestMethod]
    public void A_function_is_called_through_an_unmanaged_function_pointer_that_Load_resolves_by_export_name()
    {
        var text = Functions();

        StringAssert.Contains(text, "delegate* unmanaged[Cdecl]<uint, byte> s_SDL_Init;");
        StringAssert.Contains(text, "s_SDL_Init = (delegate* unmanaged[Cdecl]<uint, byte>)Resolve(getExport, \"SDL_Init\");");
        StringAssert.Contains(text, "throw new EntryPointNotFoundException(");
        StringAssert.Contains(text, "public static void Load(Func<string, nint> getExport)");
    }

    [TestMethod]
    public void An_opaque_struct_that_a_function_uses_is_declared_so_the_pointer_has_a_target()
    {
        var types = Gen.Run(Header, c => c with { Functions = ["SDL_CreateWindow"] }).Types;

        StringAssert.Contains(types, "public struct SDL_Window");
    }

    [TestMethod]
    public void A_listed_function_that_no_header_declares_fails_loudly_with_its_name()
    {
        var error = Assert.ThrowsExactly<BindgenException>(() => Gen.Run(Header, c => c with { Functions = ["SDL_Missing"] }));

        StringAssert.Contains(error.Message, "SDL_Missing");
    }
}

/// <summary>Runs the generator over one in-memory header.</summary>
internal static class Gen
{
    public static GeneratedOutput Run(string header, Func<BindgenConfig, BindgenConfig> configure)
    {
        var config = configure(new BindgenConfig { Headers = ["test.h"] });
        var headers = new Dictionary<string, string> { ["test.h"] = header };
        return Generator.Generate(config, name => headers[name]);
    }
}
