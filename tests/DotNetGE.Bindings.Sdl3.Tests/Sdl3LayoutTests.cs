using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.Sdl3.Tests;

/// <summary>The generated C# structs have the size and field offsets the C headers give, so a struct SDL fills in is read where it was written.</summary>
[TestClass]
public sealed class Sdl3LayoutTests
{
    [TestMethod]
    public void Every_bound_struct_has_the_C_size_and_field_offsets()
    {
        var failures = Sdl3Layout.Verify();

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures));
    }

    [TestMethod]
    public void The_event_union_is_the_128_bytes_of_the_C_union_though_only_some_members_are_bound()
    {
        unsafe
        {
            Assert.AreEqual(128, sizeof(SDL_Event));
            Assert.AreEqual(40, sizeof(SDL_KeyboardEvent));
        }
    }

    [TestMethod]
    public void Functions_are_not_callable_before_the_library_is_loaded_and_say_so()
    {
        Assert.IsFalse(Sdl3.IsLoaded);
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Sdl3.SDL_Quit());

        StringAssert.Contains(error.Message, "SDL_Quit");
    }

    [TestMethod]
    public void Load_names_the_first_function_the_library_lacks()
    {
        var error = Assert.ThrowsExactly<EntryPointNotFoundException>(() => Sdl3.Load(_ => 0));

        StringAssert.Contains(error.Message, "SDL_");
        Assert.IsFalse(Sdl3.IsLoaded);
    }
}
