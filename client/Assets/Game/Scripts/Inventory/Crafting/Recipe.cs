using System.Collections;
using System.Collections.Generic;
using UnityEngine;


[CreateAssetMenu(fileName = "Recipe", menuName = "Crafting/Recipe", order = 51)]
public class Recipe : ScriptableObject
{
    public string namecraft;
    public string namecraft_ru;
    public string craft_id;

    public List<InventoryItem> required = new List<InventoryItem>();
    
    public InventoryItem result;




}

public class SmeltRecipe
{
    public string namecraft;
    public string namecraft_ru;

    public List<InventoryItem> required = new List<InventoryItem>();

    public InventoryItem result;




}

