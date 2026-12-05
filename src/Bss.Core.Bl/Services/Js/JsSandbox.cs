using Jint;

namespace Bss.Core.Bl.Services.Js;

/// <summary>
/// The limits every Jint engine that runs formulas gets (the evaluation engine and the formula check on save).
/// Formulas are admin-authored, but a mistake (an endless loop, runaway recursion, a huge allocation) must stop with
/// an error instead of hanging the shared engine or crashing the process. No CLR access: never call AllowClr.
///
/// Measured on today's formulas (all 70, golden run, 2026-12-05), per evaluation: at most about 1,800 statements,
/// 1 MB allocated, a call depth of 4, and 16 ms (the first, cold call; 1 to 3 ms after). The limits leave 15 to 60
/// times that.
/// </summary>
public static class JsSandbox
{
    /// <summary>Wall-clock limit per evaluation (checked between statements).</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(500);

    /// <summary>Statements per evaluation: stops endless loops within milliseconds.</summary>
    public const int MaxStatements = 100_000;

    /// <summary>Bytes allocated on the evaluating thread per evaluation (checked between statements).</summary>
    public const long MaxMemoryBytes = 32 * 1024 * 1024;

    /// <summary>
    /// Nested JS calls. Unlimited recursion overflows the .NET stack, which kills the process; a request thread
    /// holds between 1,000 and 2,000 plain nested calls (measured with Jint 3.1.1 on a 1.5 MB thread stack).
    /// </summary>
    public const int MaxRecursionDepth = 64;

    /// <summary>Array length: one statement can't allocate a huge array between memory checks.</summary>
    public const uint MaxArraySize = 100_000;

    /// <summary>Applies the limits, and turns off eval and the Function constructor (see below).</summary>
    public static Options ApplyLimits(this Options options)
        => options
            .TimeoutInterval(Timeout)
            .MaxStatements(MaxStatements)
            .LimitMemory(MaxMemoryBytes)
            .LimitRecursion(MaxRecursionDepth)
            .MaxArraySize(MaxArraySize)
            .RegexTimeoutInterval(Timeout)
            // eval and new Function start a nested script run, which resets the time, statement and memory
            // counters: with them a formula slips past every limit. No formula needs them.
            .DisableStringCompilation();
}
