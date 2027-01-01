namespace CraftPivot;

/// <summary>Opt-in local evaluation with the classic solver as fallback.</summary>
public static class NeuralAssist
{
    public static CraftSolver Solver { get; } = new(ExpertEvaluation.Choose);
}
