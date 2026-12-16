using System;
using System.Text;

namespace System.Runtime.CompilerServices
{
    // Lets netstandard2.0 compile the init accessors of the linked MessageFormat 2 parser.
    internal static class IsExternalInit
    {
    }
}

namespace DotNetGE.Text.Localisation
{
    /// <summary>
    /// The baker's stand-in for the engine's <c>Nfc</c>, which is built on the runtime's pinned Unicode tables and cannot be linked into a build-time library.
    /// The baker runs on a full .NET host, where <c>string.Normalize</c> is complete; here it only decides whether a message is well formed, so a host
    /// that cannot normalise leaves a name as written and the runtime parse (which uses the engine's own NFC) stays the authority.
    /// </summary>
    internal static class Nfc
    {
        public static string Normalize(string text)
        {
            try
            {
                return text.Normalize(NormalizationForm.FormC);
            }
            catch (ArgumentException)
            {
                return text;
            }
        }
    }
}
