using Bss.Core.Bl.Enums;
using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Core.Bl.Configuration;

/// <summary>
/// Sport settings read by more than one module (section <c>CoreSports</c> in <c>Bss.Core.Bl.config.json</c>).
/// </summary>
[Configuration]
public class CoreSportsConfiguration
{
    /// <summary>
    /// Per engine, the computation the admin Sport Manager builds sport formulas from (today <c>js_formula_template</c>).
    /// A template is never a sport: the sport catalogue leaves these names out.
    /// </summary>
    public Dictionary<ComputationEngine, string> SportFormulaTemplateNames { get; set; } = [];
}
