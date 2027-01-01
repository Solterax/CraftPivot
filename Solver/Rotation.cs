namespace CraftPivot;

record MacroInput(uint Id, string Name, RecipeStats Stats, uint Table, int RecipeLevel, bool Expert,
    int Craftsmanship, int Control, int Initial);

internal record Rotation(MacroInput Input, Move[] Moves);
