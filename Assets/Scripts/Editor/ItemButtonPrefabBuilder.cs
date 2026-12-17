using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tworzy prefaby przycisku na przedmiot (ItemButton) i jego klocka (ItemBlock) na wzór szarego przycisku
/// i szarego klocka. Działa sam, gdy prefabów brakuje; ręcznie: menu „Toys Revolution”.
/// Wygląd jest tymczasowy: przycisk ma wygenerowane obrazki (Art/Sprites/ButtonsAndBlocks/Item),
/// klocek to szary klocek w kolorze morskim. Podmień obrazki w prefabach, gdy będą gotowe grafiki.
/// </summary>
[InitializeOnLoad]
public static class ItemButtonPrefabBuilder
{
    private const string PrefabDir = "Assets/Prefabs/ButtonsAndBlocks";
    private const string ButtonPath = PrefabDir + "/ItemButton.prefab";
    private const string BlockPath = PrefabDir + "/ItemBlock.prefab";
    private const string GrayButtonPath = PrefabDir + "/GrayButton.prefab";
    private const string GrayBlockPath = PrefabDir + "/GrayBlock.prefab";
    private const string SpriteDir = "Assets/Art/Sprites/ButtonsAndBlocks/Item";
    private const string DefaultWeaponPath = "Assets/Scripts/Inventory/Weapons/Pickaxe.asset";

    private static readonly Color BlockTint = new Color(0.55f, 0.88f, 0.84f, 1f);

    static ItemButtonPrefabBuilder()
    {
        EditorApplication.delayCall += () => Ensure(false);
    }

    [MenuItem("Toys Revolution/Utwórz prefaby przycisku na przedmiot")]
    private static void Manual()
    {
        if (File.Exists(ButtonPath) || File.Exists(BlockPath))
        {
            if (!EditorUtility.DisplayDialog("Prefaby przycisku na przedmiot",
                    "Prefaby ItemButton i ItemBlock już istnieją. Utworzyć je od nowa (zmiany w prefabach przepadną)?",
                    "Utwórz od nowa", "Anuluj"))
                return;
        }
        Ensure(true);
    }

    private static void Ensure(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        bool needButton = force || !File.Exists(ButtonPath);
        bool needBlock = force || !File.Exists(BlockPath);
        if (!needButton) UpgradeButton();
        if (!needButton && !needBlock) return;
        if (!File.Exists(GrayButtonPath) || !File.Exists(GrayBlockPath))
        {
            Debug.LogWarning("[ItemButton] Brak prefabów GrayButton / GrayBlock – nie można utworzyć prefabów przycisku na przedmiot.");
            return;
        }

        try
        {
            if (needButton) BuildButton();
            if (needBlock) BuildBlock();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ItemButton] Utworzono prefaby: " + (needButton ? ButtonPath + " " : "") + (needBlock ? BlockPath : ""));
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[ItemButton] Nie udało się utworzyć prefabów: " + ex);
        }
    }

    // ---------------- przycisk ----------------

    /// <summary>Istniejący prefab bez czerwonego wciśnięcia: dostaje zielony i czerwony obrazek wciśnięcia.</summary>
    private static void UpgradeButton()
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPath);
        var ibAsset = asset != null ? asset.GetComponent<ItemButton>() : null;
        if (ibAsset == null || ibAsset.pressedWrongSprite != null) return;
        try
        {
            var right = MakeSprite("ItemButton_PressedRight", true, PlateColor.Green);
            var wrong = MakeSprite("ItemButton_PressedWrong", true, PlateColor.Red);
            var root = PrefabUtility.LoadPrefabContents(ButtonPath);
            try
            {
                var ib = root.GetComponent<ItemButton>();
                ib.pressedSprite = right;
                ib.pressedWrongSprite = wrong;
                PrefabUtility.SaveAsPrefabAsset(root, ButtonPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[ItemButton] Prefab ItemButton dostał zielony i czerwony wygląd wciśnięcia.");
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[ItemButton] Nie udało się zaktualizować prefabu: " + ex);
        }
    }

    private static void BuildButton()
    {
        var idle = MakeSprite("ItemButton_Idle", false, PlateColor.Teal);
        var pressed = MakeSprite("ItemButton_PressedRight", true, PlateColor.Green);
        var wrong = MakeSprite("ItemButton_PressedWrong", true, PlateColor.Red);

        var root = PrefabUtility.LoadPrefabContents(GrayButtonPath);
        try
        {
            root.name = "ItemButton";

            // ButtonRegister wymaga ButtonBase – zdejmujemy go na chwilę, żeby podmienić szary przycisk
            var reg = root.GetComponent<ButtonRegister>();
            if (reg != null) Object.DestroyImmediate(reg, true);

            var gray = root.GetComponent<GrayButton>();
            int group = 0;
            AudioClip press = null, release = null;
            if (gray != null)
            {
                group = gray.groupId;
                press = gray.pressSound;
                release = gray.releaseSound;
                Object.DestroyImmediate(gray, true);
            }

            var ib = root.AddComponent<ItemButton>();
            ib.groupId = group;
            ib.pressSound = press;
            ib.releaseSound = release;
            ib.clickSound = press;
            ib.idleSprite = idle;
            ib.pressedSprite = pressed;
            ib.pressedWrongSprite = wrong;
            ib.requiredWeapon = AssetDatabase.LoadAssetAtPath<WeaponConfig>(DefaultWeaponPath);

            root.AddComponent<ButtonRegister>();

            var sr = root.GetComponent<SpriteRenderer>();
            sr.sprite = idle;
            sr.color = Color.white;

            var old = root.transform.Find("RequiredIcon");
            if (old != null) Object.DestroyImmediate(old.gameObject, true);
            var iconGo = new GameObject("RequiredIcon");
            iconGo.transform.SetParent(root.transform, false);
            var isr = iconGo.AddComponent<SpriteRenderer>();
            isr.sortingLayerID = sr.sortingLayerID;
            isr.sortingOrder = sr.sortingOrder + 1;
            ib.iconRenderer = isr;
            ib.RefreshIcon();

            PrefabUtility.SaveAsPrefabAsset(root, ButtonPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ---------------- klocek ----------------

    private static void BuildBlock()
    {
        var root = PrefabUtility.LoadPrefabContents(GrayBlockPath);
        try
        {
            root.name = "ItemBlock";
            var gray = root.GetComponent<ColorBlock>();
            ColorBlock.BlockType type = ColorBlock.BlockType.Deadly;
            bool extended = true;
            Sprite ext = null, hid = null;
            AudioClip extSnd = null, hidSnd = null;
            if (gray != null)
            {
                type = gray.blockType;
                extended = gray.isExtendedAtStart;
                ext = gray.extendedSprite;
                hid = gray.hiddenSprite;
                extSnd = gray.extendedSound;
                hidSnd = gray.hiddenSound;
                Object.DestroyImmediate(gray, true);
            }

            var b = root.AddComponent<ItemBlock>();
            b.groupId = 0;
            b.blockType = type;
            b.isExtendedAtStart = extended;
            b.extendedSprite = ext;
            b.hiddenSprite = hid;
            b.extendedSound = extSnd;
            b.hiddenSound = hidSnd;

            var sr = root.GetComponent<SpriteRenderer>();
            if (sr != null) sr.color = BlockTint;

            PrefabUtility.SaveAsPrefabAsset(root, BlockPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ---------------- tymczasowe obrazki przycisku ----------------

    private enum PlateColor { Teal, Green, Red }

    private static Sprite MakeSprite(string name, bool pressed, PlateColor color)
    {
        string path = SpriteDir + "/" + name + ".png";
        if (!File.Exists(path))   // własna grafika podmieniona w tym pliku nie jest nadpisywana
        {
            Directory.CreateDirectory(SpriteDir);
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var clear = new Color(0f, 0f, 0f, 0f);
            var ink = new Color(0.23f, 0.15f, 0.09f, 1f);
            Color top, side, shine, glow;
            switch (color)
            {
                case PlateColor.Green:
                    top = new Color(0.36f, 0.82f, 0.36f, 1f); side = new Color(0.16f, 0.45f, 0.18f, 1f);
                    shine = new Color(0.75f, 1f, 0.72f, 1f); glow = new Color(0.45f, 1f, 0.4f, 1f);
                    break;
                case PlateColor.Red:
                    top = new Color(0.88f, 0.3f, 0.24f, 1f); side = new Color(0.5f, 0.13f, 0.1f, 1f);
                    shine = new Color(1f, 0.7f, 0.62f, 1f); glow = new Color(1f, 0.3f, 0.22f, 1f);
                    break;
                default:
                    top = pressed ? new Color(0.33f, 0.64f, 0.60f, 1f) : new Color(0.50f, 0.86f, 0.81f, 1f);
                    side = new Color(0.20f, 0.44f, 0.41f, 1f);
                    shine = new Color(0.78f, 0.96f, 0.93f, 1f); glow = new Color(0f, 0f, 0f, 0f);
                    break;
            }

            const int x0 = 5, x1 = 59, y0 = 5;
            int y1 = pressed ? 56 : 59;
            int lift = pressed ? 2 : 7;                 // wysokość „boku” płytki
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    Color c = clear;
                    // poświata wokół świecącej płytki
                    if (glow.a > 0f && !InRound(x, y, x0, y0, x1, y1, 9))
                    {
                        float d = DistToRound(x, y, x0, y0, x1, y1, 9);
                        if (d < 5f) c = new Color(glow.r, glow.g, glow.b, 0.75f * (1f - d / 5f));
                    }
                    if (InRound(x, y, x0, y0, x1, y1, 9))
                    {
                        bool border = !InRound(x, y, x0 + 2, y0 + 2, x1 - 2, y1 - 2, 7);
                        if (border) c = ink;
                        else if (y < y0 + lift) c = side;
                        else if (y < y0 + lift + 2) c = ink;
                        else if (y >= y1 - (pressed ? 5 : 6) && x > x0 + 8 && x < x1 - 20) c = shine;
                        else c = top;
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.spritePixelsPerUnit = 64;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.filterMode = FilterMode.Bilinear;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    /// <summary>Odległość piksela od brzegu prostokąta z zaokrąglonymi rogami (0 w środku).</summary>
    private static float DistToRound(int x, int y, int x0, int y0, int x1, int y1, int r)
    {
        float px = x + 0.5f, py = y + 0.5f;
        float cx = Mathf.Clamp(px, x0 + r, x1 - r);
        float cy = Mathf.Clamp(py, y0 + r, y1 - r);
        float d = Mathf.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)) - r;
        return Mathf.Max(0f, d);
    }

    /// <summary>Czy piksel leży w prostokącie [x0,x1)×[y0,y1) z zaokrąglonymi rogami o promieniu r.</summary>
    private static bool InRound(int x, int y, int x0, int y0, int x1, int y1, int r)
    {
        if (x < x0 || x >= x1 || y < y0 || y >= y1) return false;
        float px = x + 0.5f, py = y + 0.5f;
        float cx = Mathf.Clamp(px, x0 + r, x1 - r);
        float cy = Mathf.Clamp(py, y0 + r, y1 - r);
        float dx = px - cx, dy = py - cy;
        return dx * dx + dy * dy <= r * r;
    }
}
