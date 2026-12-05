using System.Text.RegularExpressions;
using Bss.Infrastructure.Errors.Abstractions;

namespace Bss.Core.Bl.Models;

/// <summary>
/// A computation name is a plain identifier: a letter or underscore, then letters, digits and underscores
/// (ASCII only). Names are used as keys in the formula engine and by other formulas
/// (<c>context.metrics.&lt;name&gt;</c>), so nothing else is allowed.
/// </summary>
public static partial class ComputationName
{
    public const string Rule = "A computation name must start with a letter or an underscore and contain only "
        + "letters, digits and underscores (A-Z, a-z, 0-9, _).";

    public static bool IsValid(string? name) => name is not null && Identifier().IsMatch(name);

    /// <exception cref="OperationException">The name breaks <see cref="Rule"/> (an invalid request).</exception>
    public static string EnsureValid(string? name)
        => IsValid(name)
            ? name!
            : throw new OperationException(Rule, OperationErrorCodes.InvalidRequest);

    // \z, not $: $ also matches before a final newline.
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}
