using StatisticsAnalysisTool.Imortais;
using Key = StatisticsAnalysisTool.Imortais.ImortaisLootRules.LootKey;

var t0 = new DateTime(2026, 12, 14, 19, 0, 0, DateTimeKind.Utc);
var passed = 0;

void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL " + name);
    passed++;
}

// Duplicata
var waz = new Key("Sr Waz", "Inimigo", 1234, 1, t0);
Check(!ImortaisLootRules.IsSamePickup(null, waz), "sem loot anterior não é duplicata");
Check(ImortaisLootRules.IsSamePickup(waz, waz with { UtcPickupTime = t0.AddMilliseconds(300) }), "mesmo pickup repetido em 300 ms é duplicata");
Check(ImortaisLootRules.IsSamePickup(waz, waz with { LootedBy = "sr waz ", UtcPickupTime = t0.AddSeconds(1) }), "nome com caixa/espaço diferente é a mesma pessoa");
Check(!ImortaisLootRules.IsSamePickup(waz, waz with { LootedBy = "Fulano", UtcPickupTime = t0.AddMilliseconds(500) }), "BUG CORRIGIDO: outra pessoa pegando o mesmo item do mesmo corpo não é duplicata");
Check(!ImortaisLootRules.IsSamePickup(waz, waz with { UtcPickupTime = t0.AddSeconds(3) }), "mesmo item depois de 3 s é outro loot");
Check(!ImortaisLootRules.IsSamePickup(waz, waz with { Quantity = 2 }), "quantidade diferente é outro loot");
Check(!ImortaisLootRules.IsSamePickup(waz, waz with { ItemIndex = 999 }), "item diferente é outro loot");
Check(!ImortaisLootRules.IsSamePickup(waz, waz with { LootedFrom = "Outro corpo" }), "corpo diferente é outro loot");
Check(ImortaisLootRules.IsSamePickup(waz with { UtcPickupTime = t0.AddSeconds(1) }, waz), "janela vale nos dois sentidos");

// Envio ao War Room independe dos filtros da tela
Check(ImortaisLootRules.ShouldSendToWarRoom(isSilver: false, isTrash: false, isMobLoot: false, mobLootEnabled: false), "loot de jogador sempre vai");
Check(!ImortaisLootRules.ShouldSendToWarRoom(true, false, false, true), "prata não vai");
Check(!ImortaisLootRules.ShouldSendToWarRoom(false, true, false, true), "lixo não vai");
Check(!ImortaisLootRules.ShouldSendToWarRoom(false, false, true, false), "mob desligado não vai");
Check(ImortaisLootRules.ShouldSendToWarRoom(false, false, true, true), "mob ligado vai");

// Item desconhecido
Check(!ImortaisLootRules.IsKnownTrash(null, false), "item desconhecido não é lixo");
Check(ImortaisLootRules.IsKnownTrash("T4_TRASH", false), "TRASH conhecido é lixo");
Check(!ImortaisLootRules.IsKnownTrash("T4_TRASH", true), "prata nunca é lixo");
Check(!ImortaisLootRules.IsKnownTrash("T8_2H_HOLYSTAFF@3", false), "item normal não é lixo");
Check(ImortaisLootRules.ItemNameForWarRoom(null, 4321) == "UNKNOWN_ITEM_4321", "desconhecido vai com o índice");
Check(ImortaisLootRules.ItemNameForWarRoom(" T8_CAPE ", 1) == "T8_CAPE", "nome conhecido é mantido");

Console.WriteLine($"PASS loot logger: {passed} verificações (duplicata por quem lootou, envio sem filtro de tela, item desconhecido)");
