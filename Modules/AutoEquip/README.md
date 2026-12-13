# 自动装备（Auto Equip）

主角装备自动升级辅助 Mod。在**部队界面右上角**点「自动装备」按钮 → 扫描背包 → 列出更高 Tier/品质的可替换项 → 确认后一键替换。随时可进部队界面操作，跟经验池一样方便。

目标游戏：Bannerlord 1.5.7（PC / Steam）
版本：v1.0.0

## 功能

- **手动触发**：部队界面右上角「自动装备」按钮，不自动打扰。
- **范围**：**当前物品栏正在查看的那套装备**（战斗 / 日常 / 潜行，由 `SPInventoryVM.ActiveEquipment` 决定），只改这一套、不碰其它两套。头/身/腿/手/披风 + 武器槽 + （可选）坐骑槽。
- **判定**：背包物品比当前装备 Tier 更高即候选；Tier 相同时比品质；再比价值（>10%）。
- **确认**：原版 Inquiry 弹窗一次列出所有候选，点「全部替换」才执行；旧装备自动退回背包。
- **安全**：不做空槽填充、不动同伴、不改存档结构；移除 Mod 无残留。

## MCM 配置

游戏内 选项 → Mod 配置 → **自动装备**。全局设置。

- 启用自动装备
- 最低 Tier 差（默认 1）
- 最低品质差（默认 1，Poor<Inferior<Common<Fine<Masterwork<Legendary）
- 整理武器槽（默认开）/ 整理防具槽（默认开）/ 整理坐骑槽（默认关）
- 详细日志（调试）

## 前置依赖

MCM（Bannerlord.MBOptionScreen 5.13.1）+ UIExtenderEx 3.0.3。无 Harmony 依赖。

加载顺序：MCM → UIExtenderEx → AutoEquip。

## 构建与安装

```powershell
.\build.ps1  -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
.\install.ps1 -BannerlordGameDir "G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
```

## 日志

`文档\Mount and Blade II Bannerlord\Configs\ModLogs\AutoEquip.log`

## API 依据（1.5.7 反射确认）

- `Equipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex, EquipmentElement)` — 写装备槽
- `Equipment.GetEquipmentFromSlot(EquipmentIndex)` / `IsItemFitsToSlot(EquipmentIndex, ItemObject)`
- `EquipmentElement.Item / ItemModifier / ItemValue`
- `ItemObject.Tier`（ItemTiers Tier1~6）/ `ItemModifier.ItemQuality`（Poor~Legendary）
- `ItemRoster.GetElementCopyAtIndex / AddToCounts / GetItemNumber`（`TaleWorlds.CampaignSystem.Roster`）
- `InformationManager.ShowInquiry(InquiryData, false)`
