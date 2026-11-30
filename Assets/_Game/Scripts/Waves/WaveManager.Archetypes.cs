using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public partial class WaveManager
{
    // =========================================================
    // WAVE ARCHETYPES
    // =========================================================

    // Волны чередуются по фиксированному циклу из восьми слотов,
    // чтобы у каждой был свой характер: рой → осада → вылазка →
    // снова. Слот определяет и архетип, и высоту волны, и её акцент,
    // поэтому подъёмы и спады совпадают по смыслу, а не случайно.
    private WaveArchetype GetArchetypeForWave(
        int wave)
    {
        switch (GetWaveSlot(wave))
        {
            case 1:
            case 5:
                return WaveArchetype.Swarm;

            case 3:
            case 7:
                return WaveArchetype.Siege;

            case 6:
                return WaveArchetype.Hunt;

            default:
                return WaveArchetype.Standard;
        }
    }

    private WaveApproach GetApproachForWave(
        int wave,
        WaveModifier modifier)
    {
        WaveApproach pick = modifier.Has(WaveModifier.Ambush)
            ? WaveApproach.Flanks
            : MapMechanicManager.PickWaveApproach(lastWaveApproach, wave > 1);

        lastWaveApproach = pick;
        return pick;
    }

// Высота волны внутри восьмиволнового цикла. Смысл слотов:
//   0 — отдых после босса
//   1 — рой с напором
//   2 — передышка, первая дальняя угроза
//   3 — осада
//   4 — отдых
//   5 — рой с другой стороны
//   6 — вылазка за элитой
//   7 — пик цикла
//
// Раньше разброс здесь был основным источником «горки» сложности
// (≈ -16% … +12%). Теперь главный ритм задаёт уровень волны
// (лёгкая / сложная, см. WaveDifficulty), поэтому таблица сжата
// почти до единицы и работает как фактура поверх него: слот по-прежнему
// чуть выше или ниже соседей, но уже не перебивает чередование, иначе
// «лёгкая» волна в слоте пика оказывалась бы тяжелее «сложной» в слоте
// отдыха — а это прямое противоречие тому, что игрок видит на экране.
private static readonly float[] SlotIntensity =
    {
        0.97f,
        1.00f,
        0.98f,
        1.02f,
        0.96f,
        1.00f,
        0.99f,
        1.06f
    };

    // Модификатор — не украшение каждой волны, а акцент. Слоты с
    // характером (1, 3, 5, 6, 7) несут свой акцент всегда, а слоты-
    // передышки (0, 2, 4) могут получить случайный и только с шансом
    // меньше половины. Итог: около трети волн остаются полностью
    // обычными, иначе «особенность» перестаёт быть особенной.
    private WaveModifier GetModifierForWave(
        int wave)
    {
        if (wave < minModifierWave)
            return WaveModifier.None;

        switch (GetWaveSlot(wave))
        {
            case 1:
                return PickSlotModifier(
                    FastSlotPool,
                    wave);

            case 3:
                return PickSlotModifier(
                    RangedSlotPool,
                    wave);

            case 5:
                return PickSlotModifier(
                    AmbushSlotPool,
                    wave);

            case 6:
                return PickSlotModifier(
                    EliteSlotPool,
                    wave);

            case 7:
                return PickSlotModifier(
                    PeakSlotPool,
                    wave);
        }

        // Акцент на отдыхе — редкость, а не правило.
        if (wave >= minModifierWave + 2 &&
            Random.value < extraModifierChance)
        {
            return PickSlotModifier(
                CalmSlotPool,
                wave);
        }

        return WaveModifier.None;
    }

    // Слот «навала». «Заход с флангов» здесь почти всегда, но не
    // всегда: иначе вторая волна каждого цикла была бы гарантированным
    // заходом, и цикл читался бы наизусть.
    private static readonly WaveModifier[] FastSlotPool =
    {
        WaveModifier.FastAssault,
        WaveModifier.FastAssault,
        WaveModifier.Ambush
    };

    // Кандидаты для «спокойных» слотов: только лёгкие акценты.
    // Тяжёлые ситуации (охота, мины, последний рубеж) на отдыхе
    // не ставятся — иначе тихая волна оказывалась бы тяжелее
    // предыдущей громкой, и ритм пульса ломался бы.
    private static readonly WaveModifier[] CalmSlotPool =
    {
        WaveModifier.FastAssault,
        WaveModifier.RangedAssault
    };

    // Слот с дальниками по умолчанию, но «мины» и «заход с
    // флангов» здесь равновероятны: иначе игрок выучивает
    // «четвёртая волна — всегда обстрел».
    private static readonly WaveModifier[] RangedSlotPool =
    {
        WaveModifier.RangedAssault,
        WaveModifier.DangerZone,
        WaveModifier.Ambush
    };

    // Слот захода с флангов по умолчанию, но с равными шансами
    // «мины» и «навал».
    private static readonly WaveModifier[] AmbushSlotPool =
    {
        WaveModifier.Ambush,
        WaveModifier.DangerZone,
        WaveModifier.FastAssault
    };

    // Слот охоты на элиту почти всегда остаётся охотой: это
    // единственный слот, где она уместна, и без элиты слот
    // просто дублирует соседние. Охота требует волну 7+,
    // где элита и так появляется в общей смеси.
    private static readonly WaveModifier[] EliteSlotPool =
    {
        WaveModifier.EliteHunt,
        WaveModifier.EliteHunt,
        WaveModifier.RangedAssault
    };

    // Пик цикла: самый широкий набор. Здесь и «последний рубеж»,
    // и всё остальное, что обычно придерживается для отдыха.
    private static readonly WaveModifier[] PeakSlotPool =
    {
        WaveModifier.LastStand,
        WaveModifier.DangerZone,
        WaveModifier.Ambush,
        WaveModifier.EliteHunt,
        WaveModifier.FastAssault
    };

    // Выбор акцента из слота с двумя ограничениями: не повторять
    // слишком недавно и не ставить тяжёлый акцент впритык к
    // предыдущему тяжёлому. Оба условия убирают предсказуемость,
    // но выбор остаётся внутри фиксированного пула слота —
    // структура «лёгкая → тяжёлая» восьмиволнового цикла
    // сохраняется.
    private WaveModifier PickSlotModifier(
        WaveModifier[] pool,
        int wave)
    {
        int memory =
            Mathf.Clamp(modifierMemoryLength, 1, 6);

        // Тяжёлые акценты: дорогие по вниманию и по урону.
        bool previousWasHeavy =
            recentModifiers.Count > 0 &&
            IsHeavyModifier(recentModifiers[recentModifiers.Count - 1]);

        int allowed = pool.Length;
        WaveModifier fallback = WaveModifier.None;

        // Считаем веса: подходящие кандидаты получают вес 1,
        // повторённые — 0. Дальше взвешенный выбор, поэтому
        // дубли в пуле (EliteSlotPool) работают как вес.
        float totalWeight = 0f;
        int[] weights = new int[pool.Length];

        for (int i = 0; i < pool.Length; i++)
        {
            WaveModifier candidate = pool[i];

            weights[i] = 1;

            if (WasUsedRecently(candidate, memory))
            {
                weights[i] = 0;
                continue;
            }

            // Два тяжёлых акцента подряд — это не «разнообразие»,
            // а две тяжёлые волны в ряд без передышки.
            if (previousWasHeavy &&
                IsHeavyModifier(candidate) &&
                recentModifiers.Count > 0)
            {
                int wavesSinceHeavy =
                    wave - lastHeavyModifierWave;

                if (wavesSinceHeavy <
                    Mathf.Max(heavyModifierCooldown, 1))
                {
                    weights[i] = 0;
                    continue;
                }
            }

            totalWeight += weights[i];

            if (fallback == WaveModifier.None)
                fallback = candidate;
        }

        // Все кандидаты в памяти: не превращаем волну в обычную,
        // просто берём самый далёкий из использованных.
        if (totalWeight <= 0f)
            return PickLeastRecent(pool, memory);

        float roll = Random.Range(0f, totalWeight);

        for (int i = 0; i < pool.Length; i++)
        {
            if (weights[i] <= 0)
                continue;

            roll -= weights[i];

            if (roll < 0f)
                return pool[i];
        }

        return fallback;
    }

    private bool WasUsedRecently(
        WaveModifier modifier,
        int memory)
    {
        int count = recentModifiers.Count;

        for (int i = 0; i < count && i < memory; i++)
        {
            if (recentModifiers[count - 1 - i] == modifier)
                return true;
        }

        return false;
    }

    // Самый далёкий по времени: волна всё равно получает акцент,
    // просто не тот, что только что был.
    private WaveModifier PickLeastRecent(
        WaveModifier[] pool,
        int memory)
    {
        WaveModifier best = pool[0];
        int bestDistance = -1;

        for (int i = 0; i < pool.Length; i++)
        {
            int distance = 0;

            for (int j = 0; j < recentModifiers.Count && j < memory; j++)
            {
                if (recentModifiers[recentModifiers.Count - 1 - j] ==
                    pool[i])
                {
                    distance++;
                }
            }

            if (distance > bestDistance)
            {
                bestDistance = distance;
                best = pool[i];
            }
        }

        return best;
    }

    private static bool IsHeavyModifier(
        WaveModifier modifier)
    {
        return
            modifier.Has(WaveModifier.EliteHunt) ||
            modifier.Has(WaveModifier.DangerZone) ||
            modifier.Has(WaveModifier.LastStand);
    }

    private void RememberModifier(
        WaveModifier modifier,
        int wave)
    {
        if (modifier == WaveModifier.None)
            return;

        recentModifiers.Add(modifier);

        if (IsHeavyModifier(modifier))
            lastHeavyModifierWave = wave;

        int limit =
            Mathf.Max(modifierMemoryLength, 1) + 2;

        while (recentModifiers.Count > limit)
            recentModifiers.RemoveAt(0);
    }

    // Номер слота восьмиволнового цикла. Остаток берётся
    // неотрицательным, чтобы смена забега (CurrentWave = 0)
    // не уводила индекс в минус.
    private static int GetWaveSlot(int wave)
    {
        int slot = (wave - 1) % SlotIntensity.Length;

        return slot < 0
            ? slot + SlotIntensity.Length
            : slot;
    }

    private float GetWaveIntensity(int wave)
    {
        return SlotIntensity[GetWaveSlot(wave)];
    }

    // Подпись под номером волны: архетип важнее модификатора, но
    // у обычной волны архетип безымянный, и тогда подписью
    // становится акцент — игрок хотя бы видит, что волна не «просто
    // ещё одна».
    private string GetWaveSubtitle(
        WaveArchetype archetype,
        WaveModifier modifier)
    {
        // Уровень волны (лёгкая / сложная) намеренно не показывается:
        // это внутренний ритм, и подпись выдала бы его игроку. Разница
        // должна читаться по тому, что враги стали живучее или слабее, а
        // не по названию под колонтитулом.
        switch (archetype)
        {
            case WaveArchetype.Swarm:
                return Lang.Get("wave.archetype_swarm");

            case WaveArchetype.Siege:
                return Lang.Get("wave.archetype_siege");

            case WaveArchetype.Hunt:
                return Lang.Get("wave.archetype_hunt");
        }

        return GetModifierSubtitle(modifier);
    }

    private string GetModifierSubtitle(
        WaveModifier modifier)
    {
        if (modifier.Has(WaveModifier.FastAssault))
            return Lang.Get("wave.mod_fast_assault");

        if (modifier.Has(WaveModifier.RangedAssault))
            return Lang.Get("wave.mod_ranged_assault");

        if (modifier.Has(WaveModifier.EliteHunt))
            return Lang.Get("wave.mod_elite_hunt");

        if (modifier.Has(WaveModifier.Ambush))
            return Lang.Get("wave.mod_ambush");

        if (modifier.Has(WaveModifier.DangerZone))
            return Lang.Get("wave.mod_danger_zone");

        if (modifier.Has(WaveModifier.LastStand))
            return Lang.Get("wave.mod_last_stand");

        return null;
    }

}
