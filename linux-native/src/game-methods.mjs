// Explicit callbacks already exported by the checked-in SWF. Password readback
// and unrestricted game object writes are intentionally absent from the backend.
const readOnlyGameObjects=new Set(['intLevelCap','world.myAvatar.dataLeaf.auras','world.myAvatar.target.dataLeaf.auras','world.myAvatar.target.dataLeaf.intHP']);
export const allowsGameObjectQuery=args=>Array.isArray(args)&&args.length===1&&readOnlyGameObjects.has(args[0]);
export const backendGameMethods=new Set([
  'IsLoggedIn','GetBridgeStatus','LoginLabel','Login','Logout','AreServersLoaded','Connect','GetServerName','IsClientLoading',
  'AttackMonster','CancelTarget','CancelAutoAttack','CancelTargetSelf','Jump','Join','Map','Cell','Pad','WalkToPoint','Position','SetSpawnPoint','GetMapItem','GoTo','LoadMap','MapLoadComplete',
  'Accept','Complete','CanComplete','IsInProgress','IsAvailable','GetQuestTree','LoadQuest',
  'IsMonsterAvailable','HasTarget','State','Health','HealthMax','Mana','ManaMax','AllSkillsAvailable','SkillAvailable','CheckSkillAvailability','UseSkill','GetSkillName',
  'GetInventoryItems','GetTempItems','GetHouseItems','GetBankItems','IsBankLoaded','LoadBankItems','Transfer','BankSwap','Equip','UseBoost','HasActiveBoost',
  'ResetShopInfo','LoadShop','IsShopLoaded','BuyItem','BuyItemById','SellItem','IsActionAvailable','HasDrop','AcceptDrop','RejectDrop',
  'GetMonstersInCell','GetVisibleMonstersInCell','MonstersInMap','MonsterHealth','PlayersInMap','AvatarsInMap','CheckPlayerClass','CheckPlayerInCombat',
  'Gold','Level','IsMember','IsAfk','GetFactions','Class','Rest','isAuraActive','isAuraWithStrValActive','auraComparison',
  'SetInfiniteRange','DisableAnimations','DestroyPlayers','SetLagKiller','SetWalkSpeed','SetProvokeMonsters','SetEnemyMagnet','SetSkipCutscenes','afkPostpone',
  'RoomId','RoomNumber','Username','sendClientPacket','ChangeName','ChangeGuild','SetFPS','getGameObject','native.sendServerPacket','native.beep','native.alert','native.buybackReady','native.buybackStart','native.buybackStep','native.buybackCancel'
]);
