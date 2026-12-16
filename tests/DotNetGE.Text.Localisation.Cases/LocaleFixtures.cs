using System;
using System.Collections.Generic;
using DotNetGE.Localisation;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>The String Tables the locale Cases run on: a small game with English as its default, French and Japanese.</summary>
internal static class LocaleFixtures
{
    public static readonly string[] Supported = ["en", "fr", "ja"];

    public const string English = "# main menu\nmenu.start = Start game\nmenu.quit = Quit\ncoins = .input {$count :number} .match $count one {{{$count} coin}} * {{{$count} coins}}\nhint = Press {$key} to {#color value=|#ff0000|}jump{/color}\n";

    public const string French = "menu.start = Commencer\ncoins = .input {$count :number} .match $count one {{{$count} pièce}} * {{{$count} pièces}}\nhint = Appuyez sur {$key} pour {#color value=|#ff0000|}sauter{/color}\n";

    public const string Japanese = "menu.start = ゲーム開始\n";

    public static StringKey Start => new("ui", "menu.start");

    public static StringKey Quit => new("ui", "menu.quit");

    public static StringKey Coins => new("ui", "coins");

    public static StringKey Hint => new("ui", "hint");

    /// <summary>A source with the three locales loaded and ready.</summary>
    public static MemoryStringTableSource Source()
    {
        var source = new MemoryStringTableSource();
        source.Add(StringTable.Parse("ui", "en", English));
        source.Add(StringTable.Parse("ui", "fr", French));
        source.Add(StringTable.Parse("ui", "ja", Japanese));
        return source;
    }

    public static LocaleService Service(MemoryStringTableSource source, params string[] preferred)
    {
        var service = new LocaleService(Supported, "en", source, preferred);
        service.Update();
        return service;
    }

    public static IReadOnlyDictionary<string, object?> Args(string name, object? value) => new Dictionary<string, object?> { [name] = value };
}
