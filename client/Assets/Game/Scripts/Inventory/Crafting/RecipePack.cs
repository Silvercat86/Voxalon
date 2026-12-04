using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "RecipePack", menuName = "Crafting/RecipePack", order = 52)]
public class RecipePack : ScriptableObject
{
    public List<Recipe> recipes = new List<Recipe>();
    public RecipeType recipeType;
}

public enum RecipeType
{
    Solo,
    Group,
    Sticks
}