#nullable enable
using System;

namespace StatisticsAnalysisTool.Imortais;

/// <summary>
/// Regras puras do loot enviado ao War Room, separadas do WPF para serem testadas no Linux.
/// </summary>
public static class ImortaisLootRules
{
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(2);

    public readonly record struct LootKey(string? LootedBy, string? LootedFrom, int ItemIndex, int Quantity, DateTime UtcPickupTime);

    /// <summary>
    /// O mesmo pickup chega duas vezes (OtherGrabbedLoot + caminho do loot local) com poucos ms de diferença.
    /// Só é duplicata se for o mesmo item, quantidade, corpo E a mesma pessoa que lootou: duas pessoas
    /// pegando o mesmo item do mesmo corpo em menos de 2 s são dois loots reais.
    /// </summary>
    public static bool IsSamePickup(LootKey? previous, LootKey current)
    {
        if (previous is not { } last)
        {
            return false;
        }

        return last.ItemIndex == current.ItemIndex
               && last.Quantity == current.Quantity
               && SameName(last.LootedFrom, current.LootedFrom)
               && SameName(last.LootedBy, current.LootedBy)
               && (last.UtcPickupTime - current.UtcPickupTime).Duration() <= DuplicateWindow;
    }

    /// <summary>
    /// O envio ao War Room não depende dos filtros da aba de log (pausa, só party, loot de jogador).
    /// Loot de mob continua seguindo a opção do jogador, como antes.
    /// </summary>
    public static bool ShouldSendToWarRoom(bool isSilver, bool isTrash, bool isMobLoot, bool mobLootEnabled)
        => !isSilver && !isTrash && (!isMobLoot || mobLootEnabled);

    /// <summary>Lixo só quando o item é conhecido e é TRASH. Item desconhecido (lista desatualizada) não é lixo.</summary>
    public static bool IsKnownTrash(string? uniqueName, bool isSilver)
        => !isSilver && !string.IsNullOrEmpty(uniqueName) && uniqueName.Contains("TRASH", StringComparison.Ordinal);

    /// <summary>Item fora da lista local vai com o índice, em vez de sumir.</summary>
    public static string ItemNameForWarRoom(string? uniqueName, int itemIndex)
        => string.IsNullOrWhiteSpace(uniqueName) ? $"UNKNOWN_ITEM_{itemIndex}" : uniqueName.Trim();

    private static bool SameName(string? a, string? b)
        => string.Equals(a?.Trim() ?? string.Empty, b?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
}
