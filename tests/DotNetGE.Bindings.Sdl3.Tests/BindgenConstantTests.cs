using System;
using DotNetGE.Tools.Bindgen;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.Sdl3.Tests;

/// <summary>The generator turns object-like <c>#define</c> constants into typed C# constants.</summary>
[TestClass]
public sealed class BindgenConstantTests
{
    private const string Header = """
        #define SDL_INIT_VIDEO      0x00000020u
        #define SDL_INIT_EVENTS     0x00004000u
        #define SDL_WINDOW_FULLSCREEN SDL_UINT64_C(0x0000000000000001)
        #define SDL_WINDOW_RESIZABLE  SDL_UINT64_C(0x0000000000000020)
        #define SDL_BUTTON_LEFT     1
        #define SDL_BUTTON_X1       4
        #define SDL_BUTTON_X1_SHIFTED (1 << (SDL_BUTTON_X1 - 1))
        #define SDL_BUTTON_MASK(X)  (1u << ((X)-1))
        #define SDL_BUTTON_LMASK    SDL_BUTTON_MASK(SDL_BUTTON_LEFT)
        #define SDL_KMOD_ALIAS      SDL_INIT_VIDEO
        #define SDL_PROP_WINDOW_WIN32_HWND_POINTER "SDL.window.win32.window"
        #define SDL_STANDARD_GRAVITY 9.80665f
        #define SDL_NEGATIVE (-5)
        """;

    private static string Constants(params string[] names) => Gen.Run(Header, c => c with { Constants = names }).Constants;

    [TestMethod]
    public void A_flag_written_as_an_unsigned_literal_is_a_uint_in_hexadecimal()
    {
        StringAssert.Contains(Constants("SDL_INIT_*"), "public const uint SDL_INIT_VIDEO = 0x00000020;");
    }

    [TestMethod]
    public void A_64_bit_flag_is_a_ulong()
    {
        StringAssert.Contains(Constants("SDL_WINDOW_*"), "public const ulong SDL_WINDOW_RESIZABLE = 0x0000000000000020;");
    }

    [TestMethod]
    public void A_plain_number_is_an_int_and_an_expression_over_other_constants_is_evaluated()
    {
        var text = Constants("SDL_BUTTON_LEFT", "SDL_BUTTON_X1_SHIFTED", "SDL_KMOD_ALIAS", "SDL_NEGATIVE");

        StringAssert.Contains(text, "public const int SDL_BUTTON_LEFT = 1;");
        StringAssert.Contains(text, "public const int SDL_BUTTON_X1_SHIFTED = 8;");
        StringAssert.Contains(text, "public const uint SDL_KMOD_ALIAS = 0x00000020;");
        StringAssert.Contains(text, "public const int SDL_NEGATIVE = -5;");
    }

    [TestMethod]
    public void A_string_constant_is_a_null_terminated_utf8_span()
    {
        StringAssert.Contains(Constants("SDL_PROP_*"), "public static ReadOnlySpan<byte> SDL_PROP_WINDOW_WIN32_HWND_POINTER => \"SDL.window.win32.window\"u8;");
    }

    [TestMethod]
    public void A_prefix_skips_what_it_cannot_evaluate_but_an_exact_name_fails_loudly()
    {
        var all = Constants("SDL_BUTTON_*");

        StringAssert.Contains(all, "SDL_BUTTON_LEFT");
        Assert.IsFalse(all.Contains("SDL_BUTTON_LMASK", StringComparison.Ordinal), "a constant built from a function-like macro is not bound");
        var error = Assert.ThrowsExactly<BindgenException>(() => Constants("SDL_BUTTON_LMASK"));
        StringAssert.Contains(error.Message, "SDL_BUTTON_LMASK");
    }

    [TestMethod]
    public void Constants_come_out_in_name_order_whatever_the_order_of_the_header()
    {
        var text = Constants("SDL_INIT_*");

        Assert.IsTrue(text.IndexOf("SDL_INIT_EVENTS", StringComparison.Ordinal) < text.IndexOf("SDL_INIT_VIDEO", StringComparison.Ordinal));
    }

    [TestMethod]
    public void A_name_that_matches_nothing_is_an_error_so_a_typo_in_the_config_is_not_silent()
    {
        var error = Assert.ThrowsExactly<BindgenException>(() => Constants("SDL_NOPE_*"));

        StringAssert.Contains(error.Message, "SDL_NOPE_");
    }
}
