using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using Serilog;

namespace Wafl.Suggestions;

/// <summary>Whether a word is spelled as a real word.</summary>
internal interface IWordDictionary
{
    /// <summary>Whether <paramref name="word"/> (one word, as written) has no spelling error.</summary>
    bool IsWord(string word);
}

/// <summary>
/// The Windows spell checker (the one Windows' own text boxes use, offline, including words the user
/// has added to its dictionary). Replacement suggestions leave out words it accepts: the model's misses
/// worth replacing are its invented spellings of jargon (UberP), not real words it was merely unsure of.
/// </summary>
/// <remarks>Its COM objects are created and used on thread-pool threads only (see
/// <see cref="ReplacementSuggestions"/>), never the UI thread.</remarks>
[ExcludeFromCodeCoverage]
internal sealed class WindowsDictionary : IWordDictionary, IDisposable
{
    private const int SFalse = 1;

    private ISpellChecker? _checker;

    private WindowsDictionary(ISpellChecker checker, string language)
    {
        _checker = checker;
        Language = language;
    }

    /// <summary>The language checked against, e.g. <c>en-GB</c>.</summary>
    public string Language { get; }

    /// <summary>
    /// The spell checker for the user's language, falling back to US English; null if Windows has
    /// neither (the caller then goes without the filter).
    /// </summary>
    public static WindowsDictionary? Open()
    {
        try
        {
            var factory = (ISpellCheckerFactory)new SpellCheckerFactoryClass();
            foreach (string language in new[] { CultureInfo.CurrentUICulture.Name, "en-US" }.Distinct())
            {
                factory.IsSupported(language, out int supported);
                if (supported != 0)
                {
                    return new WindowsDictionary(factory.CreateSpellChecker(language), language);
                }
            }
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "The Windows spell checker couldn't be opened");
        }

        return null;
    }

    /// <inheritdoc />
    public bool IsWord(string word)
    {
        IEnumSpellingError errors = _checker!.Check(word);
        try
        {
            int result = errors.Next(out IntPtr error);
            if (error != IntPtr.Zero)
            {
                Marshal.Release(error);
            }

            return result == SFalse;
        }
        finally
        {
            Marshal.ReleaseComObject(errors);
        }
    }

    public void Dispose()
    {
        if (_checker is not null)
        {
            Marshal.ReleaseComObject(_checker);
            _checker = null;
        }
    }

    // The Windows Spell Checking API (spellcheck.h), declared only as far as it's used. The vtable order
    // must match the header up to the last method called.
    [ComImport]
    [Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
    private class SpellCheckerFactoryClass;

    [ComImport]
    [Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IntPtr SupportedLanguages { get; }

        void IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag, out int value);

        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport]
    [Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        IntPtr LanguageTag { get; }

        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
    }

    [ComImport]
    [Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig]
        int Next(out IntPtr value);
    }
}
