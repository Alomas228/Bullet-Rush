using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Персистентное снаряжение игрока: какие оружия куплены и какое
/// снаряжено, какие способности куплены и какие снаряжены, какая одежда
/// куплена и какая надета. Хранится в PlayerPrefs (как SettingsManager),
/// не требует объекта в сцене.
///
/// Правила:
///  - Предмет с ценой &lt;= 0 считается всегда купленным (стартовый набор).
///  - Купить можно только если уровень игрока &gt;= UnlockLevel.
///  - Снарядить можно только купленный предмет.
///  - Боевых способностей/одежды может быть снаряжено несколько, оружие
///    и одежда — штучно (одно снаряжённое).
/// </summary>
public static class EquipmentManager
{
    private const string PrefsKey = "ArcadeSurvivor.Equipment";
    private const string StarterWeaponName = "Basic Rifle";

    [System.Serializable]
    private class EquipmentData
    {
        public List<string> ownedWeapons = new List<string>();
        public string equippedWeapon = StarterWeaponName;
        public List<string> ownedAbilities = new List<string>();
        public List<string> equippedAbilities = new List<string>();
        public List<string> ownedClothing = new List<string>();
        public string equippedClothing = string.Empty;
    }

    private static EquipmentData data;
    private static bool loaded;

    // =========================================================
    // STATE
    // =========================================================

    /// <summary>Имя снаряжённого оружия (пустая строка, если ещё не выбрано).</summary>
    public static string EquippedWeaponName
    {
        get
        {
            EnsureLoaded();

            return data.equippedWeapon;
        }
    }

    /// <summary>Купленные имена оружий (без учёта бесплатных).</summary>
    public static IReadOnlyList<string> OwnedWeapons
    {
        get
        {
            EnsureLoaded();

            return data.ownedWeapons;
        }
    }

    /// <summary>Имена снаряжённых способностей (могут быть обе — бомба и щит).</summary>
    public static IReadOnlyList<string> EquippedAbilityNames
    {
        get
        {
            EnsureLoaded();

            NormalizeCommonAbilities();
            return data.equippedAbilities;
        }
    }

    /// <summary>Имя надетой одежды (пустая строка, если ещё не выбрана).</summary>
    public static string EquippedClothingName
    {
        get
        {
            EnsureLoaded();

            return data.equippedClothing;
        }
    }

    // =========================================================
    // QUERIES
    // =========================================================

    /// <summary>Уровень игрока достаточен для покупки/показа оружия.</summary>
    public static bool IsUnlocked(WeaponData weapon)
    {
        if (weapon == null)
            return false;

        return IsOwned(weapon) || IsLevelReached(weapon.UnlockLevel);
    }

    /// <summary>Уровень игрока достаточен для покупки/показа способности.</summary>
    public static bool IsUnlocked(AbilityData ability)
    {
        if (ability == null)
            return false;

        return IsOwned(ability) || IsLevelReached(ability.UnlockLevel);
    }

    /// <summary>Уровень игрока достаточен для покупки/показа одежды.</summary>
    public static bool IsUnlocked(ClothingData clothing)
    {
        if (clothing == null)
            return false;

        return IsOwned(clothing) || IsLevelReached(clothing.UnlockLevel);
    }

    /// <summary>Оружие куплено (бесплатные считаются купленными всегда).</summary>
    public static bool IsOwned(WeaponData weapon)
    {
        if (weapon == null)
            return false;

        EnsureLoaded();

        return IsOwnedName(
            weapon.WeaponName,
            weapon.Price,
            data.ownedWeapons
        );
    }

    /// <summary>Способность куплена (бесплатные считаются купленными всегда).</summary>
    public static bool IsOwned(AbilityData ability)
    {
        if (ability == null)
            return false;

        EnsureLoaded();

        return data.ownedAbilities.Contains(ability.AbilityName) || IsLevelReached(ability.UnlockLevel);
    }

    /// <summary>Одежда куплена (бесплатные считаются купленными всегда).</summary>
    public static bool IsOwned(ClothingData clothing)
    {
        if (clothing == null)
            return false;

        EnsureLoaded();

        return IsOwnedName(
            clothing.ClothingName,
            clothing.Price,
            data.ownedClothing
        );
    }

    /// <summary>Способность сейчас снаряжена для забега.</summary>
    public static bool IsEquipped(AbilityData ability)
    {
        if (ability == null)
            return false;

        EnsureLoaded();

        NormalizeCommonAbilities();
        return data.equippedAbilities.Contains(
            ability.AbilityName
        );
    }

    /// <summary>Одежда сейчас надета для забега.</summary>
    public static bool IsEquipped(ClothingData clothing)
    {
        if (clothing == null)
            return false;

        string equipped = EquippedClothingName;
        if (string.IsNullOrEmpty(equipped))
            return clothing.IsDefaultOutfit;

        return string.Equals(
            equipped,
            clothing.ClothingName,
            System.StringComparison.Ordinal
        );
    }

    /// <summary>Оружие сейчас снаряжено для забега.</summary>
    public static bool IsEquipped(WeaponData weapon)
    {
        if (weapon == null)
            return false;

        return string.Equals(
            EquippedWeaponName,
            weapon.WeaponName,
            System.StringComparison.Ordinal
        );
    }

    // =========================================================
    // ACTIONS
    // =========================================================

    /// <summary>
    /// Покупка оружия: проверяет уровень игрока, текущее владение и баланс монет.
    /// При успехе списывает монеты и сохраняет покупку.
    /// </summary>
    public static bool TryPurchase(WeaponData weapon)
    {
        if (weapon == null)
            return false;

        EnsureLoaded();

        return TryPurchaseCore(
            weapon.WeaponName,
            weapon.Price,
            weapon.UnlockLevel,
            data.ownedWeapons,
            "weapon"
        );
    }

    /// <summary>
    /// Покупка способности: проверяет уровень игрока, текущее владение и баланс монет.
    /// При успехе списывает монеты и сохраняет покупку.
    /// </summary>
    public static bool TryPurchase(AbilityData ability)
    {
        if (ability == null)
            return false;

        EnsureLoaded();

        return IsOwned(ability);
    }

    /// <summary>
    /// Покупка одежды: проверяет уровень игрока, текущее владение и баланс монет.
    /// При успехе списывает монеты и сохраняет покупку.
    /// </summary>
    public static bool TryPurchase(ClothingData clothing)
    {
        if (clothing == null)
            return false;

        EnsureLoaded();

        return TryPurchaseCore(
            clothing.ClothingName,
            clothing.Price,
            clothing.UnlockLevel,
            data.ownedClothing,
            "clothing"
        );
    }

    /// <summary>Снаряжает купленное оружие для следующего забега.</summary>
    public static bool TryEquip(WeaponData weapon)
    {
        if (weapon == null)
            return false;

        if (!IsOwned(weapon))
        {
            Debug.LogWarning(
                $"[Equipment] {weapon.WeaponName}: ещё не куплено."
            );

            return false;
        }

        EnsureLoaded();

        data.equippedWeapon = weapon.WeaponName;

        Save();

        Debug.Log(
            $"[Equipment] Снаряжено: {weapon.WeaponName}."
        );

        return true;
    }

    /// <summary>
    /// Переключает снаряжение купленной способности (можно несколько сразу).
    /// Если способность уже снаряжена — снимает её, иначе снаряжает.
    /// </summary>
    public static bool TryToggleAbility(AbilityData ability)
    {
        if (ability == null)
            return false;

        if (!IsOwned(ability))
        {
            Debug.LogWarning(
                $"[Equipment] {ability.AbilityName}: ещё не куплено."
            );

            return false;
        }

        EnsureLoaded();

        NormalizeCommonAbilities();
        if(CharacterBuild.Innate(ability.Kind)||ability.IsCharacterOnly) return false;
        if (data.equippedAbilities.Contains(ability.AbilityName))
        {
            data.equippedAbilities.Remove(ability.AbilityName);

            Save();

            Debug.Log(
                $"[Equipment] Снято: {ability.AbilityName}."
            );
        }
        else
        {
            if (!HasFreeAbilitySlot(ability.IsAutomatic))
            {
                AbilityData replacement = GetAbilityReplacement(ability.IsAutomatic);
                if (replacement == null) return false;
                data.equippedAbilities.Remove(replacement.AbilityName);
            }
            if (!data.equippedAbilities.Contains(ability.AbilityName))
                data.equippedAbilities.Add(ability.AbilityName);

            Save();

            Debug.Log(
                $"[Equipment] Снаряжено: {ability.AbilityName}."
            );
        }

        return true;
    }

    public static int EquippedAbilityCount(bool automatic)
    {
        EnsureLoaded();
        NormalizeCommonAbilities();
        var manager = UpgradeManager.Instance;
        if (manager == null) return automatic ? 0 : data.equippedAbilities.Count;
        int count = 0;
        foreach (AbilityData ability in manager.GetAvailableAbilities())
            if (ability != null && ability.IsAutomatic == automatic && data.equippedAbilities.Contains(ability.AbilityName)) count++;
        return count;
    }

    public static bool HasFreeAbilitySlot(bool automatic) => EquippedAbilityCount(automatic) <
        (automatic ? AbilityPresentation.AutomaticSlots-1 : AbilityPresentation.ActiveSlots-1);

    public static AbilityData GetAbilityReplacement(bool automatic)
    {
        EnsureLoaded();
        NormalizeCommonAbilities();
        var manager = UpgradeManager.Instance;
        if (manager == null) return null;
        foreach (string name in data.equippedAbilities)
            foreach (var equipped in manager.GetAvailableAbilities())
                if (equipped != null && equipped.AbilityName == name && equipped.IsAutomatic == automatic &&
                    !CharacterBuild.Innate(equipped.Kind) && !equipped.IsCharacterOnly) return equipped;
        return null;
    }

    private static void NormalizeCommonAbilities()
    {
        if(UpgradeManager.Instance==null) return;
        var profile=CharacterBuild.Current;
        int active=0,automatic=0; bool changed=false;
        var seen=new HashSet<string>();
        for(int i=0;i<data.equippedAbilities.Count;)
        {
            AbilityData ability=null;
            foreach(var a in UpgradeManager.Instance.GetAvailableAbilities()) if(a!=null&&a.AbilityName==data.equippedAbilities[i]) { ability=a; break; }
            bool valid=ability!=null&&!ability.IsCharacterOnly&&ability.Kind!=profile.Active&&ability.Kind!=profile.Auto&&IsOwned(ability)&&seen.Add(ability.AbilityName);
            if(valid) { if(ability.IsAutomatic) valid=automatic++<2; else valid=active++<1; }
            if(!valid) { data.equippedAbilities.RemoveAt(i); changed=true; } else i++;
        }
        if(changed) Save();
    }

    /// <summary>Надевает купленную одежду (одна за раз).</summary>
    public static bool TryEquip(ClothingData clothing)
    {
        if (clothing == null)
            return false;

        if (!IsOwned(clothing))
        {
            Debug.LogWarning(
                $"[Equipment] {clothing.ClothingName}: ещё не куплено."
            );

            return false;
        }

        EnsureLoaded();

        data.equippedClothing = clothing.ClothingName;
        NormalizeCommonAbilities();

        Save();

        Debug.Log(
            $"[Equipment] Надето: {clothing.ClothingName}."
        );

        return true;
    }

    // =========================================================
    // ACHIEVEMENT GRANTS
    // =========================================================

    /// <summary>
    /// Выдаёт оружие бесплатно, минуя уровень и цену. Используется
    /// наградами за достижения. Идемпотентно.
    /// </summary>
    public static void GrantWeapon(string weaponName)
    {
        if (string.IsNullOrEmpty(weaponName))
            return;

        EnsureLoaded();

        if (data.ownedWeapons.Contains(weaponName))
            return;

        data.ownedWeapons.Add(weaponName);
        Save();

        Debug.Log($"[Equipment] Выдано оружие: {weaponName}.");
    }

    /// <summary>Выдаёт способность бесплатно (награда за достижение). Идемпотентно.</summary>
    public static void GrantAbility(string abilityName)
    {
        if (string.IsNullOrEmpty(abilityName))
            return;

        EnsureLoaded();

        if (data.ownedAbilities.Contains(abilityName))
            return;

        data.ownedAbilities.Add(abilityName);
        Save();

        Debug.Log($"[Equipment] Выдана способность: {abilityName}.");
    }

    /// <summary>Выдаёт одежду бесплатно (награда за достижение). Идемпотентно.</summary>
    public static void GrantClothing(string clothingName)
    {
        if (string.IsNullOrEmpty(clothingName))
            return;

        EnsureLoaded();

        if (data.ownedClothing.Contains(clothingName))
            return;

        data.ownedClothing.Add(clothingName);
        Save();

        Debug.Log($"[Equipment] Выдана одежда: {clothingName}.");
    }

    // =========================================================
    // SHARED HELPERS
    // =========================================================

    private static bool IsLevelReached(int unlockLevel)
    {
        return MapProgression.PlayerLevel >= unlockLevel;
    }

    private static bool IsOwnedName(
        string itemName,
        int price,
        List<string> ownedList)
    {
        if (string.IsNullOrEmpty(itemName))
            return false;

        if (price <= 0)
            return true;

        return ownedList.Contains(itemName);
    }

    private static bool TryPurchaseCore(
        string itemName,
        int price,
        int unlockLevel,
        List<string> ownedList,
        string kindLabel)
    {
        if (string.IsNullOrEmpty(itemName))
            return false;

        if (!IsLevelReached(unlockLevel))
        {
            Debug.LogWarning(
                $"[Equipment] {itemName}: уровень {unlockLevel} " +
                "не достигнут."
            );

            return false;
        }

        if (IsOwnedName(itemName, price, ownedList))
        {
            Debug.LogWarning(
                $"[Equipment] {itemName}: уже куплено."
            );

            return false;
        }

        XpManager xp = XpManager.Instance;

        if (xp == null)
        {
            Debug.LogWarning(
                "[Equipment] XpManager.Instance is null."
            );

            return false;
        }

        if (xp.GlobalCoins < price)
        {
            Debug.LogWarning(
                $"[Equipment] {itemName}: " +
                $"нужно {price}, есть {xp.GlobalCoins}."
            );

            return false;
        }

        if (!xp.TrySpendCoins(price))
            return false;

        if (!ownedList.Contains(itemName))
            ownedList.Add(itemName);

        Save();

        Debug.Log(
            $"[Equipment] Куплено: {itemName} " +
            $"({kindLabel}) за {price} монет."
        );

        return true;
    }

    // =========================================================
    // PERSISTENCE
    // =========================================================

    /// <summary>Перечитывает покупки и экипировку после облачной синхронизации.</summary>
    public static void ReloadFromStorage()
    {
        loaded = false;
        data = null;
        EnsureLoaded();
    }

    private static void EnsureLoaded()
    {
        if (loaded)
            return;

        loaded = true;

        data = new EquipmentData();

        string json =
            PlayerPrefs.GetString(PrefsKey, string.Empty);

        if (string.IsNullOrEmpty(json))
            return;

        try
        {
            EquipmentData parsed =
                JsonUtility.FromJson<EquipmentData>(json);

            if (parsed != null)
                data = parsed;
        }
        catch
        {
            data = new EquipmentData();
        }

        Normalize(data);
    }

    /// <summary>
    /// Старые сохранения не содержат новых списков — приводим их к
    /// рабочему виду, чтобы не падать на null-перечислениях.
    /// </summary>
    private static void Normalize(EquipmentData target)
    {
        if (target.ownedWeapons == null)
            target.ownedWeapons = new List<string>();

        if (target.ownedAbilities == null)
            target.ownedAbilities = new List<string>();

        if (target.equippedAbilities == null)
            target.equippedAbilities = new List<string>();

        if (target.ownedClothing == null)
            target.ownedClothing = new List<string>();

        if (string.IsNullOrEmpty(target.equippedWeapon))
            target.equippedWeapon = StarterWeaponName;

        if (target.equippedClothing == null)
            target.equippedClothing = string.Empty;
        // Formerly free skins may still be equipped in existing profiles.
        if (!string.IsNullOrEmpty(target.equippedClothing) &&
            !target.ownedClothing.Contains(target.equippedClothing))
            target.ownedClothing.Add(target.equippedClothing);
    }

    private static void Save()
    {
        EnsureLoaded();

        PlayerPrefs.SetString(
            PrefsKey,
            JsonUtility.ToJson(data)
        );

        PlayerPrefs.Save();
    }
}
