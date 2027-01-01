using System;
using Skua.Core.Backends;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Options;

namespace Skua.Core.Scripts
{
    /// <summary>
    /// Betiklerin gordugu <see cref="IScriptInterface"/> uygulamasi.
    /// Servisleri tek bir yerde olusturur ve istege bagli bir <see cref="ISkuaBackend"/>
    /// (oyun istemcisi kopru katmani) ile baglar. Arka uc bagli degilken tum servisler
    /// guvenli headless varsayilanlari dondurur.
    /// </summary>
    public class ScriptInterface : IScriptInterface
    {
        private readonly IFlashUtil _flash = new IFlashUtil();
        private readonly IScriptStatus _manager = new IScriptStatus();
        private readonly IScriptAuto _auto = new IScriptAuto();
        private readonly IScriptBoost _boosts = new IScriptBoost();
        private readonly IScriptBotStats _stats = new IScriptBotStats();
        private readonly IScriptSelfAuras _self = new IScriptSelfAuras();
        private readonly IScriptTargetAuras _target = new IScriptTargetAuras();
        private readonly IAuraMonitorService _auraMonitor = new IAuraMonitorService();
        private readonly IUltraBossHelper _ultraBossHelper = new IUltraBossHelper();
        private readonly IScriptCombat _combat = new IScriptCombat();
        private readonly IScriptKill _kill = new IScriptKill();
        private readonly IScriptHunt _hunt = new IScriptHunt();
        private readonly IScriptDrop _drops = new IScriptDrop();
        private readonly IScriptEvent _events = new IScriptEvent();
        private readonly IScriptFaction _reputation = new IScriptFaction();
        private readonly IScriptHouseInv _house = new IScriptHouseInv();
        private readonly IScriptInventory _inventory = new IScriptInventory();
        private readonly IScriptTempInv _tempInv = new IScriptTempInv();
        private readonly IScriptBank _bank = new IScriptBank();
        private readonly IScriptInventoryHelper _invHelper = new IScriptInventoryHelper();
        private readonly IScriptLite _lite = new IScriptLite();
        private readonly IScriptOption _options = new IScriptOption();
        private readonly IScriptMap _map = new IScriptMap();
        private readonly IScriptMonster _monsters = new IScriptMonster();
        private readonly IScriptPlayer _player = new IScriptPlayer();
        private readonly IScriptQuest _quests = new IScriptQuest();
        private readonly IScriptSend _send = new IScriptSend();
        private readonly IScriptShop _shops = new IScriptShop();
        private readonly IScriptSkill _skills = new IScriptSkill();
        private readonly IScriptWait _wait = new IScriptWait();
        private readonly IScriptServers _servers = new IScriptServers();
        private readonly IScriptHandlers _handlers = new IScriptHandlers();
        private readonly ICaptureProxy _gameProxy = new ICaptureProxy();
        private readonly IScriptAccounts _accounts = new IScriptAccounts();
        private readonly ScriptOptionContainer _config = new ScriptOptionContainer();

        public ScriptInterface()
            : this(null)
        {
        }

        public ScriptInterface(ISkuaBackend backend)
        {
            if (Instance == null)
                Instance = this;

            AttachBackend(backend);
        }

        /// <summary>Host'un bagladigi arka uc; null ise servisler headless varsayilan dondurur.</summary>
        public virtual ISkuaBackend Backend { get; private set; }

        /// <summary>
        /// Arka ucu baglar ve tum servislere dagitir. Host kendi <see cref="ISkuaBackend"/>
        /// uygulamasini buraya verir; onizleme/test icin <see cref="InMemorySkuaBackend"/> kullanilabilir.
        /// </summary>
        public virtual ScriptInterface AttachBackend(ISkuaBackend backend)
        {
            Backend = backend;

            _manager.Backend = backend;
            _boosts.Backend = backend;
            _self.Backend = backend;
            _target.Backend = backend;
            _auraMonitor.Backend = backend;
            _ultraBossHelper.Backend = backend;
            _combat.Backend = backend;
            _kill.Backend = backend;
            _hunt.Backend = backend;
            _drops.Backend = backend;
            _events.Backend = backend;
            _reputation.Backend = backend;
            _house.Backend = backend;
            _inventory.Backend = backend;
            _tempInv.Backend = backend;
            _bank.Backend = backend;
            _map.Backend = backend;
            _monsters.Backend = backend;
            _player.Backend = backend;
            _quests.Backend = backend;
            _send.Backend = backend;
            _shops.Backend = backend;
            _skills.Backend = backend;
            _wait.Backend = backend;
            _servers.Backend = backend;
            _handlers.Backend = backend;
            _accounts.Backend = backend;

            return this;
        }

        public override IFlashUtil Flash { get { return _flash; } }
        public override IScriptStatus Manager { get { return _manager; } }
        public override IScriptAuto Auto { get { return _auto; } }
        public override IScriptBoost Boosts { get { return _boosts; } }
        public override IScriptBotStats Stats { get { return _stats; } }
        public override IScriptSelfAuras Self { get { return _self; } }
        public override IScriptTargetAuras Target { get { return _target; } }
        public override IAuraMonitorService AuraMonitor { get { return _auraMonitor; } }
        public override IUltraBossHelper UltraBossHelper { get { return _ultraBossHelper; } }
        public override IScriptCombat Combat { get { return _combat; } }
        public override IScriptKill Kill { get { return _kill; } }
        public override IScriptHunt Hunt { get { return _hunt; } }
        public override IScriptDrop Drops { get { return _drops; } }
        public override IScriptEvent Events { get { return _events; } }
        public override IScriptFaction Reputation { get { return _reputation; } }
        public override IScriptHouseInv House { get { return _house; } }
        public override IScriptInventory Inventory { get { return _inventory; } }
        public override IScriptTempInv TempInv { get { return _tempInv; } }
        public override IScriptBank Bank { get { return _bank; } }
        public override IScriptInventoryHelper InvHelper { get { return _invHelper; } }
        public override IScriptLite Lite { get { return _lite; } }
        public override IScriptOption Options { get { return _options; } }
        public override IScriptMap Map { get { return _map; } }
        public override IScriptMonster Monsters { get { return _monsters; } }
        public override IScriptPlayer Player { get { return _player; } }
        public override IScriptQuest Quests { get { return _quests; } }
        public override IScriptSend Send { get { return _send; } }
        public override IScriptShop Shops { get { return _shops; } }
        public override IScriptSkill Skills { get { return _skills; } }
        public override IScriptWait Wait { get { return _wait; } }
        public override IScriptServers Servers { get { return _servers; } }
        public override IScriptHandlers Handlers { get { return _handlers; } }
        public override ICaptureProxy GameProxy { get { return _gameProxy; } }
        public override IScriptAccounts Accounts { get { return _accounts; } }
        public override IScriptOptionContainer Config { get { return _config; } }

        public override void SellJunk()
        {
            // Headless: cop satisi istemci gerektirir; host kendi arka ucuyla yapar.
        }
    }
}
