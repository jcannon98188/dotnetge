using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DotNetGE.Build;

/// <summary>Release notes generated from Change Fragments (ADR 0030): nobody writes them by hand.</summary>
public static class ReleaseNotes
{
    public static string Generate(string version, IReadOnlyCollection<ChangeFragment> fragments)
    {
        var sb = new StringBuilder();
        sb.Append("# DotNetGE ").Append(version).Append("\n\n");
        if (fragments.Count == 0)
        {
            sb.Append("No user-visible changes.\n");
            return sb.ToString();
        }

        foreach (var kind in new[] { FragmentKinds.Breaking, FragmentKinds.Feature, FragmentKinds.Fix, FragmentKinds.Spi })
        {
            var ofKind = fragments.Where(f => f.Kind == kind).OrderBy(f => f.Path, System.StringComparer.Ordinal).ToArray();
            if (ofKind.Length == 0)
            {
                continue;
            }

            sb.Append("## ").Append(FragmentKinds.Heading(kind)).Append("\n\n");
            foreach (var fragment in ofKind)
            {
                sb.Append("### ").Append(string.Join(", ", fragment.Packages)).Append("\n\n").Append(fragment.Body.TrimEnd()).Append("\n\n");
            }
        }

        return sb.ToString().TrimEnd() + "\n";
    }
}
