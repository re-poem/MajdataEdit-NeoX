using System;
using System.Collections.Generic;
using System.IO;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace MajdataEdit_NeoX.Types.EmbeddedResource;

/// <summary>
/// simai 语法不落盘：grammar 作为嵌入资源随程序集走，这里按 scopeName 读出来喂给 TextMate。
/// 其它语言仍交给内置的 <see cref="RegistryOptions"/>。
/// </summary>
public sealed class SimaiRegistryOptions : IRegistryOptions
{
    public const string ScopeName = "maidata.simai";

    private const string GrammarResource = "MajdataEdit_NeoX.simai.tmLanguage.json";

    private readonly RegistryOptions _inner = new(ThemeName.DarkPlus);

    public IRawGrammar? GetGrammar(string scopeName)
    {
        if (scopeName != ScopeName) return _inner.GetGrammar(scopeName);

        using var stream = typeof(SimaiRegistryOptions).Assembly.GetManifestResourceStream(GrammarResource)
            ?? throw new FileNotFoundException($"缺少语法资源 {GrammarResource}");
        using var reader = new StreamReader(stream);
        return GrammarReader.ReadGrammarSync(reader);
    }

    public ICollection<string>? GetInjections(string scopeName) => _inner.GetInjections(scopeName);

    public IRawTheme? GetTheme(string scopeName) => _inner.GetTheme(scopeName);

    public IRawTheme? GetDefaultTheme() => _inner.GetDefaultTheme();
}
