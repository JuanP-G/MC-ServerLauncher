/* The app's window, working, inside the landing page. Nothing here is real: there is no server and
   nothing leaves the page; it is one state object, the views that draw it and the actions that change it.
   The texts are the app's own (data.<lang>.js, written by web/_tools/demo_assets.py from the .resx
   files), so the page and the program always call things the same. */
(function(){
  'use strict';

  const D = window.MCSL_DEMO, ICONS = window.MCSL_ICONS;
  const esc = s => String(s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const BASE = esc(document.currentScript.src.replace(/demo\/demo\.js.*$/, '')); // it is written into the pictures' src
  const reduced = matchMedia('(prefers-reduced-motion:reduce)').matches;
  const BASE_W = 1150;

  const fill = (s, a) => s.replace(/\{(\d)\}/g, (_, i) => a[i]);
  const t = (k, ...a) => fill(D.app[k] || k, a);          // a text of the app
  const o = (k, ...a) => fill(D.own[k] || k, a);          // a text only the demo has
  const ic = n => '<svg class="ic" viewBox="0 0 20 20" aria-hidden="true"><path d="' + ICONS[n] + '"/></svg>';
  const mc = n => BASE + 'mc/' + n + '.webp';
  const pick = a => a[Math.floor(Math.random() * a.length)];
  const clock = d => (d || new Date()).toTimeString().slice(0, 8);
  const dec = (n, d) => n.toLocaleString(D.locale, { minimumFractionDigits: d, maximumFractionDigits: d });

  const TYPES = {
    Vanilla:  { c: '#5A8A42', d: 'TypeDesc_Vanilla' },
    Paper:    { c: '#C0503A', d: 'TypeDesc_Paper', fam: 'Plugins', bed: 1 },
    Purpur:   { c: '#8C5CC0', d: 'TypeDesc_Purpur', fam: 'Plugins', bed: 1 },
    Fabric:   { c: '#A8841C', d: 'TypeDesc_Fabric', fam: 'Mods', bed: 1 },
    NeoForge: { c: '#1F8A80', d: 'TypeDesc_NeoForge', fam: 'Mods' },
    Forge:    { c: '#4F7DAE', d: 'TypeDesc_Forge', fam: 'Mods' },
    Pumpkin:  { c: '#C8641E', d: 'TypeDesc_Pumpkin', exp: 1 },
    Horizon:  { c: '#B83E7C', d: 'TypeDesc_Horizon', exp: 1 }
  };
  const VERSIONS = ['26.4.1', '26.4', '26.3', '26.2', '26.1', '1.21.11', '1.21.8', '1.20.1'];

  // Projects of Modrinth; the description is the one the app shows for each.
  // Made-up modpacks: what each one is for (type and version) and the mods it brings.
  const PACKS = [
    { id: 'p1', type: 'Fabric', ver: '26.2', i: 'iso_bed', c: '#4a2f2f', n: 3.1, v: ['4.2.0', '4.1.3', '4.0.0'], mods: ['fabric-api', 'lithium', 'ferrite-core', 'chunky'] },
    { id: 'p2', type: 'Fabric', ver: '26.2', i: 'feather', c: '#3a4660', n: 1.4, v: ['2.0.1', '1.9.0'], mods: ['fabric-api', 'lithium', 'ferrite-core'] },
    { id: 'p3', type: 'NeoForge', ver: '26.1', i: 'smithing_template', c: '#2f4d27', n: 5.6, v: ['1.8.0', '1.7.2'], mods: ['ferrite-core', 'chunky', 'simple-voice-chat'] }
  ];
  const STORE = {
    Plugins: [
      { slug: 'veinminer', tag: 'qol', by: 'Miraculixx', n: 116.5, i: 'diamond_pickaxe', c: '#1d5c63' },
      { slug: 'simple-voice-chat', tag: 'social', by: 'henkelmax', n: 81.5, i: 'bell', c: '#333', client: 1 },
      { slug: 'luckperms', tag: 'permissions', by: 'lucko', n: 12.4, i: 'iso_command', c: '#274b6d' },
      { slug: 'chunky', tag: 'worldgen', by: 'pop4959', n: 24.1, i: 'iso_grass', c: '#2f4d27' },
      { slug: 'essentialsx', tag: 'management', by: 'mdcfe', n: 9.8, i: 'iso_crafting', c: '#5b3d2a' },
      { slug: 'worldedit', tag: 'building', by: 'sk89q', n: 21.3, i: 'iso_smithing', c: '#3b3b46' }
    ],
    Mods: [
      { slug: 'fabric-api', tag: 'library', by: 'modmuss50', n: 296, i: 'smithing_template', c: '#4b4638' },
      { slug: 'lithium', tag: 'performance', by: 'jellysquid3', n: 118.2, i: 'feather', c: '#3a4660' },
      { slug: 'ferrite-core', tag: 'performance', by: 'malte0811', n: 171.2, i: 'hopper', c: '#4a2f2f' },
      { slug: 'simple-voice-chat', tag: 'social', by: 'henkelmax', n: 81.5, i: 'bell', c: '#333', client: 1 },
      { slug: 'chunky', tag: 'worldgen', by: 'pop4959', n: 24.1, i: 'iso_grass', c: '#2f4d27' },
      { slug: 'jei', tag: 'utility', by: 'mezz', n: 62.7, i: 'iso_crafting', c: '#5b3d2a', client: 1 }
    ]
  };

  const COMMANDS = ['Say', 'List', 'Op', 'Deop', 'Kick', 'Ban', 'Pardon', 'WlAdd', 'WlRemove', 'Gamemode', 'Tp', 'Give',
    'TimeSet', 'Weather', 'Difficulty', 'Gamerule', 'Seed', 'SaveAll', 'Stop'];
  /* 'Cmd_Say_Title' 'Cmd_Say_Desc' 'Cmd_List_Title' 'Cmd_List_Desc' 'Cmd_Op_Title' 'Cmd_Op_Desc' 'Cmd_Deop_Title' 'Cmd_Deop_Desc'
     'Cmd_Kick_Title' 'Cmd_Kick_Desc' 'Cmd_Ban_Title' 'Cmd_Ban_Desc' 'Cmd_Pardon_Title' 'Cmd_Pardon_Desc' 'Cmd_WlAdd_Title' 'Cmd_WlAdd_Desc'
     'Cmd_WlRemove_Title' 'Cmd_WlRemove_Desc' 'Cmd_Gamemode_Title' 'Cmd_Gamemode_Desc' 'Cmd_Tp_Title' 'Cmd_Tp_Desc' 'Cmd_Give_Title' 'Cmd_Give_Desc'
     'Cmd_TimeSet_Title' 'Cmd_TimeSet_Desc' 'Cmd_Weather_Title' 'Cmd_Weather_Desc' 'Cmd_Difficulty_Title' 'Cmd_Difficulty_Desc'
     'Cmd_Gamerule_Title' 'Cmd_Gamerule_Desc' 'Cmd_Seed_Title' 'Cmd_Seed_Desc' 'Cmd_SaveAll_Title' 'Cmd_SaveAll_Desc' 'Cmd_Stop_Title' 'Cmd_Stop_Desc'
     (written out so that demo_assets.py finds the keys that are put together at run time) */

  const KINDS = [['error', 'Console_KindError', '#DB7A79'], ['warn', 'Console_KindWarn', '#D9B665'], ['chat', 'Console_KindChat', '#9CDCFE'],
    ['players', 'Console_KindPlayers', '#C5A5F5'], ['command', 'Console_KindCommand', '#FFFFFF'], ['launcher', 'Console_KindLauncher', '#7BA6CE'],
    ['info', 'Console_KindInfo', '#DDDDDD']];

  // The pages of a server's settings: "cards" is a list of cards and a card a list of rows.
  // A row: control, title, description, value, and the options of a list or what it depends on.
  const NOTIF = ['Notif_Join', 'Notif_Leave', 'Notif_Death', 'Notif_Crash', 'Notif_OptGaveUp', 'Notif_OptIdleStop', 'Notif_OptWoke'];
  const CFG = {
    look: { ic: 'image', n: 'Sset_Appearance', h: 'Sset_AppearanceHint' },
    game: { g: 'Sset_GroupGame', ic: 'games', n: 'Sset_Game', h: 'Sset_GameHint', cards: [
      [['sel', 'Cfg_Gamemode', 'Cfg_GamemodeDesc', 0, ['Gm_Survival', 'Gm_Creative', 'Gm_Adventure', 'Gm_Spectator']]],
      [['sel', 'Cfg_Difficulty', 'Cfg_DifficultyDesc', 1, ['Diff_Peaceful', 'Diff_Easy', 'Diff_Normal', 'Diff_Hard']]],
      [['num', 'Cfg_MaxPlayers', 'Cfg_MaxPlayersDesc', 20]], [['tog', 'Cfg_Pvp', 'Cfg_PvpDesc', 1]], [['tog', 'Cfg_Hardcore', 'Cfg_HardcoreDesc', 0]],
      [['tog', 'Cfg_Flight', 'Cfg_FlightDesc', 0]], [['tog', 'Cfg_CmdBlocks', 'Cfg_CmdBlocksDesc', 0]], [['num', 'Cfg_SpawnProt', 'Cfg_SpawnProtDesc', 16]]] },
    world: { ic: 'globe', n: 'Sset_World', h: 'Sset_WorldHint', cards: [
      [['num', 'Cfg_ViewDist', 'Cfg_ViewDistDesc', 10]], [['num', 'Cfg_SimDist', 'Cfg_SimDistDesc', 10]], [['tog', 'Cfg_GenStructures', 'Cfg_GenStructuresDesc', 1]]] },
    loader: { g: 'Sset_GroupServer', ic: 'cube', n: 'Sset_Loader', h: 'Sset_LoaderHint' },
    perf: { ic: 'gauge', n: 'Sset_Performance', h: 'Sset_PerformanceHint' },
    net: { ic: 'plug_connected', n: 'Sset_Network', h: 'Sset_NetworkHint', cards: [
      [['num', 'Port', 'Cfg_PortDesc', 25565]], [['tog', 'Sset_PlayitTitle', 'Sset_PlayitDesc', 1]], [['tog', 'Cfg_OnlineMode', 'Cfg_OnlineModeDesc', 1]],
      [['tog', 'Players_Whitelist', 'Cfg_WhitelistDesc', 0]]] },
    cross: { ic: 'phone', n: 'Sset_Crossplay', h: 'Sset_CrossplayHint', cards: [
      [['under', 'Crossplay_Check', 'Crossplay_HintSettings', 0]], [['under', 'NetherNet_Check', 'NetherNet_Hint', 0, 'Crossplay_Check', 'NetherNet_Warning']],
      [['under', 'MultiVersion_Check', 'MultiVersion_Hint', 0]], [['under', 'Hydraulic_Check', 'Hydraulic_Hint', 0, 'Fabric', 'Hydraulic_Unsupported']]] },
    power: { g: 'Sset_GroupAuto', ic: 'power', n: 'Sset_Power', h: 'Sset_PowerHint', intro: 'Idle_Intro', cards: [
      [['tog', 'Boot_ServerTitle', 'Boot_ServerHint', 0]], [['tog', 'Wake_EnabledCheck', 'Wake_Hint', 0], ['tog', 'Wake_WhitelistOnlyCheck', 'Wake_WhitelistOnlyHint', 1, 'Wake_EnabledCheck']],
      [['num', 'Idle_MinutesLabel', 'Idle_Hint', 0]]] },
    backups: { ic: 'archive', n: 'Sset_Backups', h: 'Sset_BackupsHint', cards: [
      [['tog', 'Backup_EnabledCheck', 'Backup_Hint', 1]], [['num', 'Backup_RetentionLabel', 'Backup_RetentionDesc', 5], ['num', 'Backup_ManualRetentionLabel', 'Backup_ManualRetentionDesc', 5]],
      [['tog', 'Backup_AutoWhilePlaying', '', 1], ['num', 'Backup_IntervalLabel', '', 60], ['note', 'Backup_AutoHint']]] },
    alerts: { ic: 'alert', n: 'Sset_Notifications', h: 'Sset_NotificationsHint' },
    disk: { gap: 1, ic: 'hard_drive', n: 'Sset_Storage', h: 'Sset_StorageHint' },
    adv: { ic: 'wrench', n: 'Sset_Advanced', h: 'Sset_AdvancedHint' }
  };
  const SETTINGS = { general: ['settings', 'Set_General'], notif: ['alert', 'Notif_Section'], ads: ['megaphone', 'Set_News'], colors: ['color', 'Set_Colors'], players: ['people', 'Players'] };
  const COLORS = { ok: '#6FB57F', info: '#7BA6CE', warn: '#D9B665', bad: '#DB7A79', chat: '#9CDCFE', players: '#C5A5F5' };

  // ------------------------------------------------------------------ the state
  let S, ui, root, win, nextId, timers = [];
  const later = (ms, f) => { const id = setTimeout(() => { timers = timers.filter(x => x !== id); f(); }, reduced ? Math.min(ms, 400) : ms); timers.push(id); };

  function server(p){
    const s = Object.assign({ id: nextId++, state: 'off', players: [], known: [], ops: [], white: [], whiteOn: false, banned: [], installed: [], backups: [],
      log: [], cfg: {}, max: 20, cpu: 0, ram: 0, cpuH: [], ramH: [], up: 0, disk: [0.3, 0, 0.02, 0.4], motd: [p.name, ''], wait: 0, seed: '-4172144997902289642' }, p);
    s.ramBase = s.ram || 2.2;
    for (let i = 0; i < 40; i++) { s.cpuH.push(s.cpu + Math.sin(i / 3) * 2); s.ramH.push(s.ram * (0.86 + i * 0.0035)); }
    return s;
  }

  function fresh(){
    timers.forEach(clearTimeout); timers = []; nextId = 1;
    const now = Date.now(), H = 3600e3;
    const line = (at, text, kind) => ({ t: at, text, kind: kind || 'info' });
    const sv = server({ name: o('srv1'), type: 'Paper', ver: '26.2', port: 25565, state: 'on', players: ['Steve', 'Alex', 'Kai'], known: ['Alex', 'Kai', 'Steve', 'Sunny'],
      ops: ['Steve'], white: ['Steve', 'Alex', 'Kai', 'Sunny'], banned: ['Griefer99'], cpu: 14, ram: 3.4, up: 4560, disk: [1.38, 0.64, 0.02, 0.12],
      motd: ['§a' + o('motd1') + ' §8| §e' + o('motd2'), '§7' + o('motd3')], grass: 1, addr: 'survival-friends.gl.joinmc.link', installed: [{ slug: 'luckperms', tag: 'permissions', on: 1 }] });
    sv.log = bootLines(sv).map(l => line('18:42:0' + (3 + Math.min(6, l[2] || 0)), l[0], l[1])).concat([
      line('18:44:31', 'Steve joined the game', 'players'), line('18:44:35', '<Steve> ' + o('chat1'), 'chat'), line('18:45:02', 'Alex joined the game', 'players'),
      line('18:45:10', '<Alex> ' + o('chat2'), 'chat'), line('18:51:20', 'Kai joined the game', 'players'), line('18:52:03', 'Steve has made the advancement [We Need to Go Deeper]'),
      line('18:53:47', 'Alex was slain by Zombified Piglin', 'players'), line('18:53:52', '<Alex> ' + o('chat3'), 'chat'), line('18:58:14', '<Kai> ' + o('chat4'), 'chat')]);
    sv.backups = [[1, 'Backup_TriggerAuto', 1], [2, 'Backup_TriggerAuto', 1], [5, 'Backup_TriggerManual', 0], [25, 'Backup_TriggerStop', 1], [28, 'Backup_TriggerStart', 1]]
      .map(b => ({ id: nextId++, at: now - b[0] * H, why: b[1], auto: b[2], mb: 612 - b[0] * 3 }));
    const cr = server({ name: o('srv2'), type: 'Fabric', ver: '26.2', port: 25566, state: 'on', max: 10, players: ['Sunny'], known: ['Sunny'], ops: ['Sunny'], cpu: 6, ram: 2.1, up: 10920,
      addr: 'builds-castle.gl.joinmc.link', bed: 'builds-castle-bedrock.at.ply.gg', installed: [{ slug: 'fabric-api', tag: 'library', on: 1 }, { slug: 'lithium', tag: 'performance', on: 1 }, { slug: 'ferrite-core', tag: 'performance', on: 0 }], disk: [0.52, 0.24, 0.01, 0.06] });
    cr.log = bootLines(cr).map(l => line('19:01:40', l[0], l[1])).concat([line('19:02:11', 'Sunny joined the game', 'players'), line('19:03:40', '<Sunny> ' + o('chat5'), 'chat')]);
    cr.backups = [{ id: nextId++, at: now - 3 * H, why: 'Backup_TriggerStart', auto: 1, mb: 240 }];
    const ad = server({ name: o('srv3'), type: 'NeoForge', ver: '26.1', port: 25567, max: 8, disk: [0.3, 0, 0.01, 0.7] });
    const sk = server({ name: 'Skyblock', type: 'Purpur', ver: '26.2', port: 25568, max: 16, addr: 'skyblock-island.gl.joinmc.link', disk: [0.15, 0.12, 0.01, 0.04] });
    const tun = (name, addr, port, paused) => ({ id: nextId++, name, addr, port, paused: !!paused });
    S = { servers: [sv, cr, ad, sk], linked: true, set: {}, colors: Object.assign({}, COLORS), read: Object.fromEntries(D.news.map((_, i) => [i, i > 0])),
      tunnels: [tun(cr.name, cr.addr, 25566), tun(cr.name + ' 2', 'builds-castle-2.gl.joinmc.link', 25566), tun('old-test', 'old-test.gl.joinmc.link', 25590), tun('Skyblock', sk.addr, 25568), tun(sv.name, sv.addr, 25565)] };
    ui = { sec: 'servers', sel: sv.id, tab: 'console', kinds: {}, find: '', cmd: '', hist: [], q: {}, bk: 'all', nf: 'all', side: 0, sort: 0, page: 'look', set: 'general', news: 0, draft: {} };
  }

  const cur = () => S.servers.find(s => s.id === ui.sel);
  const family = s => TYPES[s.type].fam;
  const say = (k, d) => d === undefined ? k : d;
  const cfgOf = (s, k, d) => k in ui.draft ? ui.draft[k] : k === 'Cfg_MaxPlayers' ? s.max : k === 'Port' ? s.port : k === 'Players_Whitelist' ? +s.whiteOn
    : k === 'Ae_Folder' && !s.cfg[k] ? 'D:\\Minecraft\\' + s.name : k === 'Ae_Jar' && !s.cfg[k] ? jar(s) || s.type.toLowerCase() + '.exe' : k === 'Ae_Java' && !s.cfg[k] ? 'java' : say(s.cfg[k], undefined) === undefined ? d : s.cfg[k];

  // ------------------------------------------------------------------ the simulated servers
  function jar(s){ return s.type === 'Fabric' ? 'fabric-server-launch.jar' : s.type === 'Pumpkin' || s.type === 'Horizon' ? '' : s.type.toLowerCase() + '-' + s.ver + '.jar'; }

  function bootLines(s){
    const native = !jar(s);
    const l = [[t('Status_Starting').replace(/\.+$/, '') + ': ' + (native ? s.type.toLowerCase() + '.exe' : 'java -Xms2G -Xmx6G -jar "' + jar(s) + '" nogui'), 'launcher', 0]];
    if (!native) l.push(['[bootstrap] Running Java 25 (OpenJDK 64-Bit Server VM 25+36-LTS; Eclipse Adoptium Temurin-25+36)', 'info', 0], ['Loaded 1585 recipes', 'info', 2], ['Loaded 1688 advancements', 'info', 2]);
    return l.concat([['Starting minecraft server version ' + s.ver, 'info', 3], ['Loading properties', 'info', 3], ['Starting Minecraft server on *:' + s.port, 'info', 4],
      ['Preparing level "world"', 'info', 4], ['Preparing spawn area: 100%', 'info', 6], ['Done (' + (native ? '0.412' : '8.914') + 's)! For help, type "help"', 'info', 6]]);
  }

  function log(s, text, kind){
    const l = { t: clock(), text, kind: kind || 'info' };
    s.log.push(l); if (s.log.length > 220) s.log.shift();
    if (s.id !== ui.sel || ui.sec !== 'servers' || ui.tab !== 'console' || ui.view) return;
    const box = root.querySelector('.log'); if (!box) return;
    const end = box.scrollHeight - box.scrollTop - box.clientHeight < 40;
    if (lineShown(l)) box.insertAdjacentHTML('beforeend', logLine(l));
    if (end) box.scrollTop = box.scrollHeight;
    root.querySelectorAll('[data-count]').forEach(b => { b.textContent = s.log.filter(x => x.kind === b.dataset.count).length; });
  }

  function start(s, done){
    if (s.state !== 'off') return;
    s.state = 'starting'; s.log = []; s.up = 0; s.cpu = 38; s.ram = 0.6; s.cpuH = s.cpuH.map(() => 0); s.ramH = s.ramH.map(() => 0); render();
    bootLines(s).forEach((l, i, all) => later(300 + i * 330, () => {
      if (s.state !== 'starting') return;
      log(s, l[0], l[1]);
      if (i < all.length - 1) return;
      s.state = 'on'; s.cpu = 9; s.ram = s.ramBase; render();
      if (done) done();
      const who = (s.known.length ? s.known : ['Steve', 'Alex']).slice(0, 2);
      who.forEach((p, n) => later(3500 + n * 4200, () => join(s, p)));
    }));
  }
  function stop(s, then){
    if (s.state !== 'on') return;
    s.state = 'stopping'; s.no = 0; log(s, 'Stopping the server'); render();
    later(500, () => { s.players.forEach(p => log(s, p + ' left the game', 'players')); s.players = []; log(s, 'Saving worlds'); render(); });
    later(1500, () => {
      log(s, 'All dimensions are saved'); s.state = 'off'; s.cpu = s.ram = s.up = 0;
      if (cfgOf(s, 'Backup_EnabledCheck', 1)) addBackup(s, 'Backup_TriggerStop', 1);
      render(); if (then) later(300, then);
    });
  }
  function join(s, p){
    if (s.state !== 'on' || s.players.includes(p)) return;
    if (s.banned.includes(p)) return refuse(s, p, 'ban', 'You are banned from this server.');
    if (s.whiteOn && !s.white.includes(p)) return refuse(s, p, 'white', 'You are not white-listed on this server!');
    if (s.players.length >= s.max) return refuse(s, p, 'full', 'The server is full!');
    if (s.no && s.no.who === p) s.no = 0;
    s.players.push(p); if (!s.known.includes(p)) s.known.push(p);
    log(s, p + ' joined the game', 'players'); render();
  }
  function refuse(s, p, why, said){ log(s, p + ' lost connection: ' + said); s.no = { who: p, why: why }; render(); }
  function leave(s, p, why){ if (!s.players.includes(p)) return; s.players = s.players.filter(x => x !== p); if (why) log(s, why); log(s, p + ' left the game', 'players'); }
  function addBackup(s, why, auto){
    s.backups.unshift({ id: nextId++, at: Date.now(), why, auto, mb: Math.round(s.disk[0] * 440) + 5 });
    const max = cfgOf(s, auto ? 'Backup_RetentionLabel' : 'Backup_ManualRetentionLabel', 5);
    let n = 0; s.backups = s.backups.filter(b => !!b.auto !== !!auto || ++n <= max);
  }

  const MODES = { survival: 'Survival', creative: 'Creative', adventure: 'Adventure', spectator: 'Spectator' };
  function command(s, raw){
    const text = raw.trim().replace(/^\//, ''); if (!text || s.state !== 'on') return;
    ui.hist.unshift(text); log(s, '> ' + text, 'command');
    const a = text.split(/\s+/), c = a[0].toLowerCase(), who = a[1], rest = a.slice(1).join(' ');
    const find = n => s.known.find(p => p.toLowerCase() === (n || '').toLowerCase()) || n;
    const p = find(who), bad = () => { log(s, 'Unknown or incomplete command, see below for error', 'error'); log(s, text + '<--[HERE]', 'error'); };
    const online = n => s.players.includes(n) || (log(s, 'No player was found', 'error'), false);
    const act = {
      say: () => rest ? (log(s, '[Server] ' + rest, 'chat'), s.players.length && later(1400, () => { const q = pick(s.players.length ? s.players : ['Steve']); if (s.state === 'on' && s.players.length) log(s, '<' + q + '> ' + pick([o('re1'), o('re2'), o('re3')]), 'chat'); })) : bad(),
      list: () => log(s, 'There are ' + s.players.length + ' of a max of ' + s.max + ' players online: ' + s.players.join(', ')),
      help: () => COMMANDS.forEach(k => log(s, '/' + t('Cmd_' + k + '_Title'))),
      op: () => who ? (s.ops.includes(p) || s.ops.push(p), log(s, 'Made ' + p + ' a server operator')) : bad(),
      deop: () => who ? (s.ops = s.ops.filter(x => x !== p), log(s, 'Made ' + p + ' no longer a server operator')) : bad(),
      kick: () => who ? online(p) && leave(s, p, 'Kicked ' + p + ': ' + (a.slice(2).join(' ') || 'Kicked by an operator')) : bad(),
      ban: () => who ? (s.banned.includes(p) || s.banned.push(p), log(s, 'Banned ' + p + ': ' + (a.slice(2).join(' ') || 'Banned by an operator.')), leave(s, p)) : bad(),
      pardon: () => who ? (s.banned = s.banned.filter(x => x !== p), log(s, 'Unbanned ' + p)) : bad(),
      whitelist: () => {
        const q = find(a[2]);
        if (who === 'on' || who === 'off') { s.whiteOn = who === 'on'; log(s, 'Whitelist is now turned ' + who); }
        else if (who === 'add' && q) { s.white.includes(q) || s.white.push(q); log(s, 'Added ' + q + ' to the whitelist'); }
        else if (who === 'remove' && q) { s.white = s.white.filter(x => x !== q); log(s, 'Removed ' + q + ' from the whitelist'); }
        else if (who === 'list') log(s, 'There are ' + s.white.length + ' whitelisted player(s): ' + s.white.join(', '));
        else bad();
      },
      gamemode: () => MODES[who] ? log(s, a[2] ? 'Set ' + find(a[2]) + "'s game mode to " + MODES[who] + ' Mode' : 'A player is required to run this command here', a[2] ? 'info' : 'error') : bad(),
      tp: () => a[2] ? log(s, 'Teleported ' + p + ' to ' + a.slice(2).join(' ')) : bad(),
      give: () => a[2] ? online(p) && log(s, 'Gave ' + (a[3] || 1) + ' [' + a[2].replace('minecraft:', '').replace(/_/g, ' ').replace(/\b\w/g, m => m.toUpperCase()) + '] to ' + p) : bad(),
      time: () => who === 'set' && a[2] ? log(s, 'Set the time to ' + ({ day: 1000, noon: 6000, night: 13000, midnight: 18000 }[a[2]] || parseInt(a[2], 10) || 0)) : bad(),
      weather: () => /^(clear|rain|thunder)$/.test(who) ? log(s, 'Set the weather to ' + ({ clear: 'clear', rain: 'rain', thunder: 'rain & thunder' }[who])) : bad(),
      difficulty: () => { const i = ['peaceful', 'easy', 'normal', 'hard'].indexOf(who); if (i < 0) return bad(); s.cfg.Cfg_Difficulty = i; log(s, 'The difficulty has been set to ' + who[0].toUpperCase() + who.slice(1)); },
      gamerule: () => a[2] ? log(s, 'Gamerule ' + who + ' is now set to: ' + a[2]) : bad(),
      seed: () => log(s, 'Seed: [' + s.seed + ']'),
      'save-all': () => { log(s, 'Saving the game (this may take a moment!)'); later(700, () => log(s, 'Saved the game')); },
      stop: () => stop(s)
    }[c];
    (act || bad)();
  }

  // ------------------------------------------------------------------ pieces
  const btn = (label, a, icon, cls, extra) => '<button type="button" class="b ' + (cls || '') + '" data-a="' + esc(a) + '" ' + (extra || '') + '>' + (icon ? ic(icon) : '') + (label ? '<span>' + esc(label) + '</span>' : '') + '</button>';
  const tip = k => 'aria-label="' + esc(k) + '" title="' + esc(k) + '"';
  const toggle = (on, a, label, dis) => '<button type="button" role="switch"' + (dis ? ' disabled' : '') + ' class="tg' + (on ? ' on' : '') + '" aria-checked="' + !!on + '" aria-label="' + esc(label) + '" data-a="' + esc(a) + '"><i></i></button>';
  const input = (k, v, ph, extra) => '<input class="in" data-k="' + k + '" value="' + esc(v === undefined || v === null ? '' : v) + '" placeholder="' + esc(ph || '') + '"' + (/aria-label/.test(extra) ? '' : ' aria-label="' + esc(ph || k) + '"') + ' autocomplete="off" spellcheck="false" ' + (extra || '') + '>';
  const badge = type => '<b class="ty" style="background:' + TYPES[type].c + '">' + type + '</b>';
  const STATE = { on: ['Status_Running', 'ok'], off: ['Status_Stopped', 'bad'], starting: ['Status_Starting', 'warn'], stopping: ['Status_Stopping', 'warn'] };
  const stateOf = s => '<span class="' + STATE[s.state][1] + '">' + t(STATE[s.state][0]) + '</span>';
  const dot = s => '<i class="dot ' + STATE[s.state][1] + '"></i>';
  const face = s => s.grass || s.pic ? '<img src="' + mc(s.pic || 'grass_side') + '" alt="">' : ic('server');
  const progress = '<div class="load"><i></i></div>';

  const MC = { 0: '#000000', 1: '#0000AA', 2: '#00AA00', 3: '#00AAAA', 4: '#AA0000', 5: '#AA00AA', 6: '#FFAA00', 7: '#AAAAAA', 8: '#555555', 9: '#5555FF', a: '#55FF55', b: '#55FFFF', c: '#FF5555', d: '#FF55FF', e: '#FFFF55', f: '#FFFFFF' };
  const FMT = { l: 'font-weight:900', o: 'font-style:italic', n: 'text-decoration:underline', m: 'text-decoration:line-through' };
  const motd = l => { let c = '#AAA', f = []; return l.split('§').map((p, i) => { if (i) { if (FMT[p[0]]) f.push(FMT[p[0]]); else { c = MC[p[0]] || '#AAA'; f = []; } p = p.slice(1); } return p && '<span style="color:' + c + ';' + f.join(';') + '">' + esc(p) + '</span>'; }).join(''); };
  const codes = l => (l.match(/^(§.)+/) || [''])[0];
  const plain = l => l.replace(/§./g, '');

  function spark(h, color, area, max){
    const w = 200, y = v => 30 - Math.min(1, v / max) * 28;
    const pts = h.map((v, i) => (i * w / (h.length - 1)).toFixed(1) + ',' + y(v).toFixed(1)).join(' ');
    return '<svg class="sp" viewBox="0 0 200 32" preserveAspectRatio="none" aria-hidden="true">' + (area ? '<polygon points="0,32 ' + pts + ' 200,32" fill="' + color + '" opacity=".28"/>' : '') +
      '<polyline points="' + pts + '" fill="none" stroke="' + color + '" stroke-width="1.5" vector-effect="non-scaling-stroke"/></svg>';
  }
  const uptime = n => n < 60 ? n + 's' : n < 3600 ? Math.floor(n / 60) + 'm ' + String(n % 60).padStart(2, '0') + 's' : Math.floor(n / 3600) + 'h ' + String(Math.floor(n % 3600 / 60)).padStart(2, '0') + 'm';
  const cpuBox = s => '<small>CPU</small><b>' + (s.state === 'off' ? '—' : Math.round(s.cpu) + ' %') + '</b>' + (s.state === 'off' ? '' : spark(s.cpuH, '#6FB57F', 0, 60));
  const ramBox = s => '<small>RAM</small><b>' + (s.state === 'off' ? '—' : dec(s.ram, 1) + ' GB') + '</b>' + (s.state === 'off' ? '' : spark(s.ramH, '#5A8AB5', 1, 5));
  const upBox = s => '<small>' + t('Uptime') + '</small><b>' + (s.up ? uptime(s.up) : '—') + '</b>';
  const tpsBox = s => '<small>' + t('Perf_Label') + '</small><b>' + (s.state === 'on' ? t('Perf_TpsFmt', dec(20, 1)) : '—') + '</b>' + (s.state === 'on' ? '<em class="ok">' + t('Perf_WordMsptFmt', t('Perf_Good'), dec(4 + s.cpu / 3, 1)) + '</em>' : '');

  // ------------------------------------------------------------------ views
  function rail(){
    const mark = +(S.set.News_BadgeTitle || 0);
    const item = (id, icon, label, dotted) => '<button type="button" class="rl' + (ui.sec === id ? ' on' : '') + '" data-a="sec:' + id + '"' + (ui.sec === id ? ' aria-current="page"' : '') + '>' + ic(icon) + (dotted ? '<u class="m' + mark + '">' + (mark ? '' : D.news.filter((_, i) => !S.read[i]).length) + '</u>' : '') + '<span>' + esc(label) + '</span></button>';
    return '<nav class="rail" aria-label="MC Server Launcher">' + item('servers', 'server', t('Servers')) + item('tunnels', 'globe', t('Nav_Tunnels')) + item('news', 'megaphone', t('Whatsnew_Title'), mark < 3 && D.news.some((_, i) => !S.read[i])) +
      '<s></s>' + item('settings', 'settings', t('Settings_Title')) + item('about', 'info', t('Nav_About')) + '</nav>';
  }

  function serversView(){
    const list = S.servers.map(s => '<div class="sv' + (s.id === ui.sel && ui.view !== 'new' ? ' on' : '') + '"><button type="button" class="svb" data-a="sel:' + s.id + '">' + dot(s) +
      '<span class="svn"><b>' + esc(s.name) + '</b><span>' + badge(s.type) + stateOf(s) + '</span></span>' + (s.state === 'on' ? '<em class="ok">' + s.players.length + '/' + s.max + '</em>' : '') + '</button>' +
      (s.id === ui.sel && ui.view !== 'new' ? '<button type="button" class="x" data-a="del" ' + tip(t('Del_Title')) + '>' + ic('delete') + '</button>' : '') + '</div>').join('');
    const s = cur();
    return '<aside class="side"><header><dm-h3>' + t('Servers') + '</dm-h3>' + btn(t('New_Button'), 'new', 'add', 'out') + '</header><div class="scr list" data-s="list">' + list + '</div></aside>' +
      '<div class="main">' + (ui.view === 'new' ? newView() : !s ? '<p class="empty">' + t('EmptyState') + '</p>' : ui.view === 'cfg' ? cfgView(s) : detail(s)) + '</div>';
  }

  // The apps an invitation is sent with: their marks are the ones of Views/InviteView.axaml (Simple Icons, CC0).
  const CHANNELS = [
    ['WhatsApp', '#25D366', 'M17.472 14.382c-.297-.149-1.758-.867-2.03-.967-.273-.099-.471-.148-.67.15-.197.297-.767.966-.94 1.164-.173.199-.347.223-.644.075-.297-.15-1.255-.463-2.39-1.475-.883-.788-1.48-1.761-1.653-2.059-.173-.297-.018-.458.13-.606.134-.133.298-.347.446-.52.149-.174.198-.298.298-.497.099-.198.05-.371-.025-.52-.075-.149-.669-1.612-.916-2.207-.242-.579-.487-.5-.669-.51-.173-.008-.371-.01-.57-.01-.198 0-.52.074-.792.372-.272.297-1.04 1.016-1.04 2.479 0 1.462 1.065 2.875 1.213 3.074.149.198 2.096 3.2 5.077 4.487.709.306 1.262.489 1.694.625.712.227 1.36.195 1.871.118.571-.085 1.758-.719 2.006-1.413.248-.694.248-1.289.173-1.413-.074-.124-.272-.198-.57-.347m-5.421 7.403h-.004a9.87 9.87 0 01-5.031-1.378l-.361-.214-3.741.982.998-3.648-.235-.374a9.86 9.86 0 01-1.51-5.26c.001-5.45 4.436-9.884 9.888-9.884 2.64 0 5.122 1.03 6.988 2.898a9.825 9.825 0 012.893 6.994c-.003 5.45-4.437 9.884-9.885 9.884m8.413-18.297A11.815 11.815 0 0012.05 0C5.495 0 .16 5.335.157 11.892c0 2.096.547 4.142 1.588 5.945L.057 24l6.305-1.654a11.882 11.882 0 005.683 1.448h.005c6.554 0 11.89-5.335 11.893-11.893a11.821 11.821 0 00-3.48-8.413Z'],
    ['Discord', '#5865F2', 'M20.317 4.3698a19.7913 19.7913 0 00-4.8851-1.5152.0741.0741 0 00-.0785.0371c-.211.3753-.4447.8648-.6083 1.2495-1.8447-.2762-3.68-.2762-5.4868 0-.1636-.3933-.4058-.8742-.6177-1.2495a.077.077 0 00-.0785-.037 19.7363 19.7363 0 00-4.8852 1.515.0699.0699 0 00-.0321.0277C.5334 9.0458-.319 13.5799.0992 18.0578a.0824.0824 0 00.0312.0561c2.0528 1.5076 4.0413 2.4228 5.9929 3.0294a.0777.0777 0 00.0842-.0276c.4616-.6304.8731-1.2952 1.226-1.9942a.076.076 0 00-.0416-.1057c-.6528-.2476-1.2743-.5495-1.8722-.8923a.077.077 0 01-.0076-.1277c.1258-.0943.2517-.1923.3718-.2914a.0743.0743 0 01.0776-.0105c3.9278 1.7933 8.18 1.7933 12.0614 0a.0739.0739 0 01.0785.0095c.1202.099.246.1981.3728.2924a.077.077 0 01-.0066.1276 12.2986 12.2986 0 01-1.873.8914.0766.0766 0 00-.0407.1067c.3604.698.7719 1.3628 1.225 1.9932a.076.076 0 00.0842.0286c1.961-.6067 3.9495-1.5219 6.0023-3.0294a.077.077 0 00.0313-.0552c.5004-5.177-.8382-9.6739-3.5485-13.6604a.061.061 0 00-.0312-.0286zM8.02 15.3312c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9555-2.4189 2.157-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.9555 2.4189-2.1569 2.4189zm7.9748 0c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9554-2.4189 2.1569-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.946 2.4189-2.1568 2.4189Z'],
    ['Telegram', '#26A5E4', 'M11.944 0A12 12 0 0 0 0 12a12 12 0 0 0 12 12 12 12 0 0 0 12-12A12 12 0 0 0 12 0a12 12 0 0 0-.056 0zm4.962 7.224c.1-.002.321.023.465.14a.506.506 0 0 1 .171.325c.016.093.036.306.02.472-.18 1.898-.962 6.502-1.36 8.627-.168.9-.499 1.201-.82 1.23-.696.065-1.225-.46-1.9-.902-1.056-.693-1.653-1.124-2.678-1.8-1.185-.78-.417-1.21.258-1.91.177-.184 3.247-2.977 3.307-3.23.007-.032.014-.15-.056-.212s-.174-.041-.249-.024c-.106.024-1.793 1.14-5.061 3.345-.48.33-.913.49-1.302.48-.428-.008-1.252-.241-1.865-.44-.752-.245-1.349-.374-1.297-.789.027-.216.325-.437.893-.663 3.498-1.524 5.83-2.529 6.998-3.014 3.332-1.386 4.025-1.627 4.476-1.635z'],
  ];
  const modsOf = s => family(s) === 'Mods' ? s.installed.filter(i => i.on).length : 0;
  // The address of the help page goes in the message as it is for everybody: nothing about the server is in it.
  const guide = () => (document.querySelector('[data-goatcounter-click="pie-guia-entrar-landing"]') || {}).href || '';
  const bed = s => s.bed && { host: s.bed, port: '41234' };

  function inviteText(s){
    const who = bed(s) ? ui.inv : 'java', b = bed(s), out = [t('Invite_MsgHello')];
    if (who !== 'bedrock') out.push([t(who === 'any' ? 'Invite_MsgIfJava' : 'Invite_MsgJava'), t('Invite_MsgAddressFmt', s.addr), t('Invite_MsgVersionFmt', s.ver, s.type), t(modsOf(s) ? 'Invite_MsgModsNeeded' : 'Invite_MsgModsNone')].join('\n'));
    if (who !== 'java') out.push([t(who === 'any' ? 'Invite_MsgIfBedrock' : 'Invite_MsgBedrock'), t('Invite_MsgAddressFmt', b.host), t('Invite_MsgPortFmt', b.port)].join('\n'));
    return out.concat(t('Invite_MsgGuide') + '\n' + guide()).join('\n\n');
  }

  function inviteView(s){
    const zip = modsOf(s) && !(bed(s) && ui.inv === 'bedrock');
    const who = (id, k) => '<button type="button" class="' + (ui.inv === id ? 'on' : '') + '" aria-pressed="' + (ui.inv === id) + '" data-a="invfor:' + id + '">' + t(k) + '</button>';
    const by = (id, label, mark) => '<button type="button" class="b by" data-a="invby:' + id + '">' + mark + '<span>' + esc(label) + '</span></button>';
    return '<div class="invite"><div class="hd">' + btn(t('Sol_Back'), 'invno', 'arrow_left') + '<dm-h3>' + t('Invite_Title') + '</dm-h3></div>' +
      (bed(s) ? '<b class="iq">' + t('Invite_Who') + '</b><div class="who">' + who('java', 'Invite_ForJava') + who('bedrock', 'Invite_ForBedrock') + who('any', 'Invite_ForAnyone') + '</div>' : '') +
      '<div class="scr inv2" data-s="invite"><div class="c msg">' + esc(inviteText(s)) + '</div><div>' +
      (zip ? '<div class="c zip">' + ic('archive') + '<div><b>' + esc(s.name) + '-mods.zip</b><small>' + (ui.zip ? t('Invite_PackReadyFmt', modsOf(s), dec(modsOf(s) * 2.3, 1) + ' MB') : t('Invite_PackPreparing')) + '</small></div>' + (ui.zip ? '' : progress) + '</div>' : '') +
      (modsOf(s) && bed(s) && ui.inv !== 'java' ? '<div class="c wrn">' + ic('warning') + '<span>' + t('Invite_BedrockMods') + '</span></div>' : '') + '</div></div>' +
      '<b class="iq">' + t('Invite_Through') + '</b><div class="bys">' + CHANNELS.map(c => by(c[0], c[0], '<svg class="ic" viewBox="0 0 24 24" aria-hidden="true" style="color:' + c[1] + '"><path d="' + c[2] + '"/></svg>')).join('') +
      by('Mail', t('Invite_Mail'), ic('mail')) + by('copy', t('Invite_JustCopy'), ic('copy')) + '</div>' +
      (ui.step ? '<ol class="c isteps">' + [ui.step === 'Discord' ? t('Invite_StepDiscord') : ui.step === 'Mail' ? t('Invite_StepMail') : ui.step === 'copy' ? t('Invite_StepCopied') : t('Invite_StepOpenedFmt', ui.step)]
        .concat(!zip ? [] : t(ui.step === 'Discord' || ui.step === 'copy' ? 'Invite_StepZipLater' : 'Invite_StepPasteZip')).map(x => '<li>' + esc(x) + '</li>').join('') + '</ol>' : '') + '</div>';
  }

  // Who was turned away, with the way to let them in.
  const NO = { white: ['Join_NotWhitelisted', 'Join_FixAdd', 'Join_Added'], ban: ['Join_Banned', 'Join_FixPardon', 'Join_Pardoned'], full: ['Join_Full', 'Join_FixLimit', ''], mods: ['Join_Mods', 'Join_FixMods', ''] };
  const notice = s => s.no ? '<div class="band no' + (s.no.ok ? ' good' : '') + '" role="status">' + ic(s.no.ok ? 'checkmark_circle' : 'warning') + '<span><b>' + esc(s.no.who) + '</b> ' + t(NO[s.no.why][s.no.ok ? 2 : 0]) + '</span>' +
    (s.no.ok ? '' : btn(t(NO[s.no.why][1]), 'nofix', 0, 'low')) + '<button type="button" class="b sq low" data-a="nohide" ' + tip(t('Tip_Hide')) + '>\u00d7</button></div>' : '';

  function detail(s){
    const busy = s.state === 'starting' || s.state === 'stopping';
    const tab = (id, label) => '<button type="button" role="tab" aria-selected="' + (ui.tab === id) + '" class="' + (ui.tab === id ? 'on' : '') + '" data-a="tab:' + id + '">' + esc(label) + '</button>';
    const total = s.disk.reduce((a, b) => a + b, 0), f = family(s);
    if (ui.tab === 'mods' && !f) ui.tab = 'console';
    return (ui.del ? '<div class="band bad">' + '<span>' + esc(t('Del_ConfirmFmt', s.name)) + '</span>' + btn(t('Del_Delete'), 'delyes', 0, 'danger') + btn(t('Cancel'), 'delno') + '</div>' : '') +
      '<div class="head"><div class="mcl"><div class="face">' + face(s) + '</div><div class="mct"><b>' + esc(s.name) + '</b><span>' + badge(s.type) + '<small>' + s.ver + '</small></span><p>' + motd(s.motd[0]) + '<br>' + motd(s.motd[1]) + '</p></div>' +
      '<div class="ping">' + '<button type="button" class="ghost" data-a="cfg:look" ' + tip(t('Sset_Appearance')) + '>' + ic('edit') + '</button>' + '<em>' + s.players.length + '/' + s.max + '</em><span class="bars ' + (s.state === 'on' ? 'on' : '') + '"><i></i><i></i><i></i><i></i><i></i></span></div></div>' +
      '<div class="ops"><span class="pill">' + dot(s) + stateOf(s) + '</span><small>' + ic('hard_drive') + t('Disk_OnDiskFmt', dec(total, 1) + ' GB') + '</small><div>' +
      btn(t('Start'), 'start', 'play', s.state === 'off' ? 'pri' : '', s.state !== 'off' ? 'disabled' : '') + btn(t('Stop'), 'stop', 'stop', '', s.state !== 'on' ? 'disabled' : '') + btn(t('Restart'), 'restart', 'arrow_clockwise', '', s.state !== 'on' ? 'disabled' : '') + btn(t('Configure'), 'cfg:look', 'settings') + '</div></div></div>' +
      notice(s) + (ui.inv && s.addr ? inviteView(s) :
      '<div class="stats"><div class="c" data-live="cpu">' + cpuBox(s) + '</div><div class="c" data-live="ram">' + ramBox(s) + '</div><div class="c" data-live="up">' + upBox(s) + '</div><div class="c"><small>' + t('Port') + '</small><b>' + s.port + '</b></div><div class="c" data-live="tps">' + tpsBox(s) + '</div></div>' +
      '<div class="c play"><div class="ad"><div><b>Playit.gg</b><small>' + (s.addr && S.linked ? t('Playit_Active') : t('Playit_Stopped')) + '</small></div><input class="in" readonly aria-label="Playit.gg" value="' + esc(s.addr || '') + '" placeholder="' + esc(t('Tunnel_Placeholder')) + '">' +
      (s.addr ? btn(t('Copy'), 'copy:' + s.addr, 'copy') : btn(t('Tun_Fix_Create'), 'mktun:' + s.id, 'add')) + btn(t('Nav_Tunnels'), 'sec:tunnels', 'globe') + btn(t('Net_TestButton'), 'nettest', 'pulse') + '<p>' + (s.addr ? t('Tunnel_StateReady') : t('Tunnel_StateNoTunnel')) + '</p>' +
      (bed(s) ? '<div><b>Bedrock</b></div><input class="in" readonly aria-label="Bedrock" value="' + esc(bed(s).host + ' : ' + bed(s).port) + '">' + btn(t('Copy'), 'copy:' + s.bed, 'copy') : '') + '</div>' +
      '<div class="iv">' + btn(t('Invite_Button'), 'inv:any', 'arrow_forward', 'pri', (s.addr ? '' : 'disabled ') + 'title="' + esc(t(s.addr ? 'Tip_Invite' : 'Tip_InviteNoAddress')) + '"') + '</div></div>' +
      '<div class="tabs" role="tablist">' + tab('console', t('Console')) + tab('players', t('Players')) + (f ? tab('mods', t(f === 'Mods' ? 'Mods' : 'Plugins')) : '') + tab('backups', t('Backups')) + '</div>' +
      '<div class="tab">' + { console: consoleTab, players: playersTab, mods: modsTab, backups: backupsTab }[ui.tab](s, busy) + '</div>');
  }

  const lineShown = l => !ui.kinds[l.kind] && (!ui.find || l.text.toLowerCase().includes(ui.find.toLowerCase()));
  const logLine = l => '<div class="k-' + l.kind + '">' + (l.kind === 'command' || l.kind === 'launcher' ? '' : '[' + l.t + ' ' + ({ error: 'ERROR', warn: 'WARN' }[l.kind] || 'INFO') + ']: ') + esc(l.text) + '</div>';

  function suggestions(){
    const q = ui.cmd.trimStart().toLowerCase(); if (!q || ui.noSuggest) return [];
    return COMMANDS.map(k => ({ title: t('Cmd_' + k + '_Title'), desc: t('Cmd_' + k + '_Desc') })).map(c => Object.assign(c, { word: c.title.split(/ [<[]/)[0] }))
      .filter(c => c.word.startsWith(q) && c.word !== q.trim()).slice(0, 5);
  }
  const suggestBox = () => { const l = suggestions(); return l.length ? l.map((c, i) => '<button type="button" tabindex="-1" class="' + (i ? '' : 'on') + '" data-a="fill:' + esc(c.word) + '"><b>' + esc(c.title) + '</b><span>' + esc(c.desc) + '</span></button>').join('') : ''; };

  function consoleTab(s){
    const off = s.state !== 'on';
    return '<div class="c con"><header><b>' + t('Console') + '</b><div class="chips">' + KINDS.map(k => '<button type="button" class="chip' + (ui.kinds[k[0]] ? '' : ' on') + '" aria-pressed="' + !ui.kinds[k[0]] + '" data-a="kind:' + k[0] + '"><i style="background:' + (S.colors[k[0]] || k[2]) + '"></i>' + t(k[1]) + ' <span data-count="' + k[0] + '">' + s.log.filter(l => l.kind === k[0]).length + '</span></button>').join('') +
      '</div>' + input('find', ui.find, t('Console_FilterPlaceholder')) + btn(t('Clear'), 'clear', 'eraser') + '</header><div class="scr log" data-s="log" tabindex="0" role="log" aria-label="' + t('Console') + '">' + s.log.filter(lineShown).map(logLine).join('') + '</div></div>' +
      (ui.help ? '<div class="c cmds scr" data-s="cmds"><p>' + t('Cmd_HelpIntro') + '</p>' + COMMANDS.map(k => { const c = t('Cmd_' + k + '_Title'); return '<button type="button" data-a="fill:' + esc(c.split(/ [<[]/)[0]) + '"><b>' + esc(c) + '</b><span>' + esc(t('Cmd_' + k + '_Desc')) + '</span></button>'; }).join('') + '</div>' : '') +
      '<form class="cmd" data-f="cmd"><div class="sug">' + suggestBox() + '</div>' + input('cmd', ui.cmd, off ? o('consoleOff') : t('Command_Placeholder'), off ? 'disabled' : '') + btn(t('Commands'), 'help', 'question_circle', 'low') + '<button class="b send" ' + (off || !ui.cmd.trim() ? 'disabled' : '') + '>' + ic('send') + '<span>' + t('Send') + '</span></button></form>';
  }

  function playersTab(s){
    if (ui.player) return playerCard(s, ui.player);
    const off = s.state !== 'on' ? 'disabled' : '', q = (ui.q.player || '').toLowerCase();
    const row = (n, b) => '<div class="row"><span>' + esc(n) + '</span>' + b + '</div>';
    return '<div class="scr pad" data-s="players"><div class="hd top"><b>' + t('Players_Manage') + '</b><s></s>' + btn(t('Refresh'), 'nop', 'arrow_clockwise', 'low') + '</div>' +
      '<div class="c"><b>' + t('Players_Connected') + ' (' + s.players.length + ')</b><small>' + t('Players_ConnectedHint') + '</small>' + s.players.map(p => row(p, btn('OP', 'op:' + p, 0, s.ops.includes(p) ? 'lit' : '', off) + btn(t('Kick'), 'kick:' + p, 0, '', off) + btn(t('Ban'), 'ban:' + p, 0, 'danger', off))).join('') + '</div>' +
      '<div class="c"><b>' + t('History_Players') + ' (' + s.known.length + ')</b><small>' + t('History_PlayersHint') + '</small>' + input('q.player', ui.q.player, t('History_Search')) + s.known.filter(p => p.toLowerCase().includes(q)).map(p => '<button type="button" class="row link" data-a="player:' + esc(p) + '"><i class="dot ' + (s.players.includes(p) ? 'ok' : '') + '"></i><span>' + esc(p) + '</span><small>' + (s.players.includes(p) ? t('History_OnlineNow') : o('yesterday')) + '</small>' + ic('chevron_right') + '</button>').join('') + '</div>' +
      '<div class="c"><b>' + t('Players_Ops') + ' (' + s.ops.length + ')</b>' + s.ops.map(p => row(p, btn(t('RemoveOp'), 'deop:' + p, 0, '', off))).join('') + '</div>' +
      '<div class="c"><div class="hd"><b>' + t('Players_Whitelist') + ' (' + s.white.length + ')</b><small>' + t(s.whiteOn ? 'Whitelist_On' : 'Whitelist_Off') + '</small>' + toggle(s.whiteOn, 'white', t('Players_Whitelist')) + '</div><small>' + t(s.whiteOn ? 'Whitelist_HintOn' : 'Whitelist_HintOff') + '</small>' +
      '<form class="line" data-f="white">' + input('q.white', ui.q.white, t('Player_Placeholder')) + '<button class="b pri">' + ic('person_add') + '<span>' + t('Add') + '</span></button></form>' + s.white.map(p => row(p, btn(t('Remove'), 'unwhite:' + p))).join('') + '</div>' +
      '<div class="c"><b>' + t('Players_Banned') + ' (' + s.banned.length + ')</b>' + s.banned.map(p => row(p, btn(t('Unban'), 'pardon:' + p))).join('') + '</div></div>';
  }

  function playerCard(s, p){
    const n = p.length * 7 + p.charCodeAt(0) % 9, on = s.players.includes(p), off = on && s.state === 'on' ? '' : 'disabled';
    const cell = (k, v) => '<div class="c"><small>' + t(k) + '</small><b>' + v + '</b></div>';
    const said = s.log.filter(l => l.text.startsWith('<' + p + '>') || l.text.startsWith(p + ' '));
    const ores = [['stone', 48], ['dirt', 22], ['oak_log', 11], ['sand', 6]];
    return '<div class="scr pad" data-s="player"><div class="hd">' + btn(t('PlayerDetails_Back'), 'player:', 'arrow_left') + '<dm-h4>' + esc(p) + '</dm-h4><small class="' + (on ? 'ok' : '') + '">' + (on ? t('History_OnlineNow') : o('yesterday')) + '</small><s></s>' + btn('OP', 'op:' + p, 0, s.ops.includes(p) ? 'lit' : '', off) + btn(t('Kick'), 'kick:' + p, 0, '', off) + btn(t('Ban'), 'ban:' + p, 0, 'danger', s.banned.includes(p) ? 'disabled' : off) + '</div>' +
      '<div class="cells">' + cell('PlayerDetails_Sessions', n) + cell('PlayerDetails_Played', Math.round(n * 1.6) + 'h ' + (n % 60) + 'm') + cell('PlayerDetails_Messages', n * 6) + cell('PlayerDetails_StatDeaths', n % 23) + cell('PlayerDetails_StatMobKills', n * 31) + cell('PlayerDetails_StatDistance', dec(n * 2.3, 1) + ' km') + '</div>' +
      '<div class="c"><b>' + t('PlayerDetails_Mined') + '</b>' + ores.map(b => '<div class="mined"><img src="' + mc(b[0]) + '" alt=""><i><u style="width:' + b[1] * 2 + '%"></u></i><small>' + (b[1] * n * 3).toLocaleString(D.locale) + '</small></div>').join('') + '</div>' +
      '<div class="c"><b>' + t('PlayerDetails_Activity') + '</b>' + (said.length ? said.slice(-8).reverse().map(l => '<div class="act"><small>' + l.t + '</small>' + esc(l.text) + '</div>').join('') : '<small>' + t('PlayerDetails_NoActivity') + '</small>') + '</div></div>';
  }

  // Choosing a modpack: the same list when a server is made and when a pack is added to one.
  const packFacts = p => t('Pack_FactsFmt', p.ver, p.type), packIcon = p => '<div class="mi" style="background:' + p.c + '"><img src="' + mc(p.i) + '" alt=""></div>';
  function packPicker(list){
    const q = (ui.q.pack || '').toLowerCase(), shown = list.filter(p => (o(p.id) + o(p.id + 'd')).toLowerCase().includes(q));
    return '<div class="line">' + input('q.pack', ui.q.pack, t('Pack_SearchPlaceholder')) + (list.length ? btn(t('Pack_OpenFile'), 'pack:' + list[list.length - 1].id, 'folder_open') : '') + '</div>' +
      (shown.length ? shown.map(p => '<article>' + packIcon(p) + '<div class="mt"><b>' + esc(o(p.id)) + '</b><small>' + packFacts(p) + ' · ' + t('Pack_DownloadsFmt', dec(p.n, 1) + ' M') + '</small><p>' + esc(o(p.id + 'd')) + '</p></div>' + btn(t('Pack_Choose'), 'pack:' + p.id) + '</article>').join('') : '<p class="empty">' + t('Pack_NoResults') + '</p>');
  }
  function packAdd(s){
    const p = PACKS.find(x => x.id === ui.pack);
    if (!p) return packPicker(PACKS.filter(x => x.type === s.type && x.ver === s.ver));
    if (ui.packed) return '<div class="pdone"><span class="ok">' + ic('checkmark_circle') + '</span><p>' + t('PackAdd_DoneFmt', esc(o(p.id)), ui.packed - 1) + '</p>' + btn(t('PackAdd_Close'), 'packok', 0, 'pri') + '</div>';
    return '<div class="c hd">' + packIcon(p) + '<div><b>' + esc(o(p.id)) + '</b><small>' + packFacts(p) + '</small></div><s></s>' + btn(t('Pack_Change'), 'pack:', 0, '', ui.packing ? 'disabled' : '') + '</div><p>' + t('PackAdd_IntroFmt', esc(o(p.id))) + '</p>' +
      (s.state === 'off' ? '' : '<p class="warn">' + t('PackAdd_Running') + '</p>') + (ui.packing ? '<b>' + t('PackAdd_Working') + '</b>' + progress : '<div>' + btn(t('PackAdd_Install'), 'packadd', 'arrow_download', 'pri', s.state === 'off' ? '' : 'disabled') + '</div>');
  }

  const info = x => D.store[x] || { title: x, text: '' };
  const tagOf = m => '<b class="cat" style="background:' + D.tags[m.tag][1] + '">' + esc(D.tags[m.tag][0]) + '</b>';
  const needs = m => m.client ? '<u>' + t('Store_NeedsClientBadge') + '</u>' : '';
  const modIcon = m => '<div class="mi" style="background:' + m.c + '"><img src="' + mc(m.i) + '" alt=""></div>';
  const getBtn = (s, m) => s.installed.some(i => i.slug === m.slug) ? '<button type="button" class="b okb" disabled>' + ic('checkmark_circle') + '<span>' + t('Store_Installed') + '</span></button>' :
    btn(t('Install'), 'install:' + m.slug, ui.inst === m.slug ? 'arrow_sync' : 'arrow_download', ui.inst === m.slug ? 'spin' : '', ui.inst ? 'disabled' : '');

  function modPage(s, m){
    const d = info(m.slug), cell = (k, v) => '<div><small>' + t(k) + '</small><b>' + v + '</b></div>';
    return '<div class="hd">' + btn(t('Store_Back'), 'mod:', 'arrow_left') + '<s></s><a class="b" target="_blank" rel="noopener" href="https://modrinth.com/project/' + m.slug + '">' + ic('open') + '<span>' + t('Store_OpenOnModrinth') + '</span></a></div>' +
      '<div class="scr mpage" data-s="mpage"><div class="hd mh">' + modIcon(m) + '<div><dm-h3>' + esc(d.title) + '</dm-h3><small>' + t('Store_ByFmt', m.by) + '</small></div><s></s>' + getBtn(s, m) + '</div>' + (ui.inst === m.slug ? progress : '') + '<div class="tagr">' + tagOf(m) + needs(m) + '</div>' +
      '<div class="cells">' + cell('Store_Downloads', dec(m.n, 1) + ' M') + cell('Store_Compatibility', '<span class="ok">' + t('Store_Compatible') + '</span>') + '</div><small>' + t('Store_CompatibleDetailFmt', s.type, s.ver) + '</small>' +
      '<dm-h4>' + t('Store_Description') + '</dm-h4><p>' + esc(d.text) + '</p><p class="dim">' + t(m.client ? 'Store_Side_NeedsClient' : 'Store_Side_ServerOnly') + '</p></div>';
  }

  function modsTab(s){
    const f = family(s), mods = f === 'Mods', q = (ui.q.mod || '').toLowerCase(), all = STORE[f], open = all.find(m => m.slug === ui.mod);
    let items = all.filter(m => (info(m.slug).title + info(m.slug).text).toLowerCase().includes(q) && (!ui.tag || m.tag === ui.tag));
    if (+ui.sort) items = items.slice().sort((a, b) => b.n - a.n);
    const more = !q && !ui.tag && !ui.more && items.length > 4; if (more) items = items.slice(0, 4);
    const kinds = mods ? '<div class="kinds">' + [[0, t('Mods')], [1, t('Kind_Modpacks')]].map(k => '<button type="button" class="b' + (+!!ui.packs === k[0] ? ' pri' : '') + '" aria-pressed="' + (+!!ui.packs === k[0]) + '" data-a="packs:' + k[0] + '">' + k[1] + '</button>').join('') + '</div>' : '';
    const panel = ui.filt ? '<div class="filt"><label>' + t('Sort_Label') + select('sort', [[0, t('Sort_Relevance')], [1, t('Sort_Downloads')]], ui.sort) + '</label><b>' + t('Filters_Categories') + '</b><div class="chips">' +
      [...new Set(all.map(m => m.tag))].map(g => '<button type="button" class="chip' + (ui.tag === g ? ' on' : '') + '" data-a="tagf:' + g + '">' + esc(D.tags[g][0]) + '</button>').join('') + '</div></div>' : '';
    const list = items.map(m => { const d = info(m.slug); return '<article>' + modIcon(m) + '<div class="mt"><b>' + esc(d.title) + needs(m) + '</b><small>' + m.by + ' <i>' + ic('arrow_download') + dec(m.n, 1) + 'M</i></small><p>' + esc(d.text) + '</p>' + (d.en ? '<p class="en" lang="en">' + esc(d.en) + '</p>' : '') + tagOf(m) + '</div><div class="mb">' + getBtn(s, m) +
      '<button type="button" class="b" data-a="mod:' + m.slug + '" ' + tip(t('Store_ViewDetails')) + '>' + ic('info') + '</button></div>' + (ui.inst === m.slug ? progress : '') + '</article>'; }).join('');
    const left = kinds && ui.packs ? kinds + '<div class="scr packs" data-s="packs">' + packAdd(s) + '</div>' : open ? modPage(s, open) :
      kinds + '<div class="find"><span class="sbox">' + input('q.mod', ui.q.mod, t(mods ? 'SearchMods_Placeholder' : 'SearchPlugins_Placeholder')) + ic('search') + '</span>' + btn(t('Filters'), 'filt', 'filter', ui.filt ? 'lit' : '') + '</div>' + panel +
      '<div class="tagr">' + '<b class="ty" style="background:' + TYPES[s.type].c + '">' + s.type + '</b><b class="ty g">' + s.ver + '</b>' + (ui.tag ? '<button type="button" class="ty g" data-a="tagf:' + ui.tag + '">' + esc(D.tags[ui.tag][0]) + ' ×</button>' : '') + '</div>' +
      '<div class="scr store" data-s="store">' + (list || '<p class="empty">' + o('nothing') + '</p>') + '</div>' + (more ? '<div class="more">' + btn(t('LoadMore'), 'more', 'chevron_down') + '</div>' : '');
    const qi = (ui.q.inst || '').toLowerCase(), own = s.installed.filter(i => i.slug.includes(qi));
    return '<div class="mods"><div class="c">' + left + '</div>' +
      '<div class="c"><div class="hd it"><b>' + t(mods ? 'Installed_Mods' : 'Installed_Plugins') + (s.installed.length ? ' <span>(' + s.installed.length + ')</span>' : '') + '</b><button type="button" class="b sq' + (ui.chk ? ' spin' : '') + '" data-a="chk" ' + tip(t('CheckUpdates')) + '>' + ic('arrow_sync') + '</button><button type="button" class="b sq" data-a="nop" ' + tip(t('Refresh')) + '>' + ic('arrow_clockwise') + '</button></div>' +
      (s.installed.length ? '<span class="sbox pre">' + ic('search') + input('q.inst', ui.q.inst, t(mods ? 'Installed_Mods' : 'Installed_Plugins')) + '</span><div class="scr" data-s="inst">' + (own.map(i => '<div class="row' + (i.on ? '' : ' dim') + '"><span>' + esc(i.slug) + '-' + s.ver + '.jar</span>' + toggle(i.on, 'modon:' + i.slug, info(i.slug).title) + '<button type="button" class="ghost red" data-a="moddel:' + i.slug + '" ' + tip(t('Tip_DeleteMod')) + '>' + ic('delete') + '</button></div>').join('') || '<p class="empty">' + t('Mods_InstalledNoMatch') + '</p>') + '</div>' : '<p class="empty">' + t(mods ? 'No_Installed_Mods' : 'No_Installed_Plugins') + '</p>') + '</div></div>';
  }

  function backupsTab(s){
    const n = a => s.backups.filter(b => !!b.auto === a).length, gb = s.backups.reduce((a, b) => a + b.mb, 0), max = k => +cfgOf(s, k, 5) || 5;
    const pile = (title, v, m, what) => '<div class="c"><small>' + title + '</small><b>' + v + ' / ' + m + '</b><i class="fill"><u style="width:' + v / m * 100 + '%"></u></i><small>' + what + '</small></div>';
    const chip = (id, k) => '<button type="button" class="chip' + (ui.bk === id ? ' on' : '') + '" data-a="bk:' + id + '">' + t(k) + '</button>';
    const shown = s.backups.filter(b => ui.bk === 'all' || (ui.bk === 'auto') === !!b.auto), today = new Date().toDateString();
    let day = '';
    const rows = shown.map(b => {
      const d = new Date(b.at), is = d.toDateString() === today ? t('Backup_Today') : Date.now() - b.at < 48 * 3600e3 ? t('Backup_Yesterday') : d.toLocaleDateString(D.locale), h = is === day ? '' : '<dm-h5>' + is + '</dm-h5>'; day = is;
      return h + '<div class="row"><b>' + clock(d).slice(0, 5) + '</b><span>' + t(b.why) + '</span><small>' + b.mb + ' MB</small>' + (ui.bkdel === b.id ? btn(t('Del_Delete'), 'bkdelyes:' + b.id, 0, 'danger') + btn(t('Cancel'), 'bkdel:0') :
        btn(t('Backup_RestoreButton'), 'restore:' + b.id, 0, '', s.state === 'off' ? '' : 'disabled title="' + esc(t('Backup_RestoreNeedsStoppedTip')) + '"') + '<button type="button" class="ghost red" data-a="bkdel:' + b.id + '" ' + tip(t('Tip_DeleteBackup')) + '>' + ic('delete') + '</button>') + '</div>';
    }).join('');
    return '<div class="bkp"><div class="piles">' + pile(t('Backup_Automatic'), n(true), max('Backup_RetentionLabel'), t('Backup_AutomaticWhat')) + pile(t('Backup_Manual'), n(false), max('Backup_ManualRetentionLabel'), t('Backup_ManualWhat')) + '<div class="c"><small>' + t('Backup_Space') + '</small><b>' + (gb > 999 ? dec(gb / 1000, 1) + ' GB' : gb + ' MB') + '</b><small>' + t(s.state === 'off' ? 'Backup_NextOnStart' : 'Backup_NextOnStop') + '</small></div></div>' +
      '<div class="hd">' + btn(t(ui.busyBk ? 'Backup_Creating' : 'Backup_NowButton'), 'backup', 'save', 'pri', ui.busyBk ? 'disabled' : '') + '<s></s>' + btn(t('Backup_AdjustLimits'), 'cfg:backups', 'settings', 'low') + '<button type="button" class="b sq" data-a="nop" ' + tip(t('Refresh')) + '>' + ic('arrow_clockwise') + '</button>' + '</div>' + (ui.busyBk ? progress : '') + '<div class="chips">' + chip('all', 'Backup_All') + chip('auto', 'Backup_Automatic') + chip('man', 'Backup_Manual') + '</div>' +
      (s.state !== 'off' && shown.length ? '<small class="note1">' + t('Backup_RestoreNeedsStoppedTip') + '</small>' : '') + '<div class="c scr bkl" data-s="bk">' + (rows || '<p class="empty">' + t(s.backups.length ? 'Backup_NoneInFilter' : 'Backup_NoneYet') + '</p>') + '</div></div>';
  }

  const typeCard = (k, on, a) => {
    const T = TYPES[k], tag = (x, c, i) => '<b class="ty" style="background:' + c + '">' + (i ? ic(i) : '') + x + '</b>';
    return '<button type="button" role="radio" aria-checked="' + on + '" class="tc' + (on ? ' on' : '') + '" style="--tc:' + T.c + '" data-a="' + a + ':' + k + '"><img src="' + BASE + 'demo/types/' + k.toLowerCase() + '.webp" alt=""><span><b>' + k + '</b><small>' + t(T.d) + '</small><span>' +
      (T.fam ? tag(t(T.fam === 'Mods' ? 'Family_Mods' : 'Family_Plugins'), T.c, T.fam === 'Mods' ? 'settings_filled' : 'puzzle_piece_filled') : '') + (T.bed ? tag(t('Badge_Bedrock'), '#3E7FB0') : k === 'NeoForge' ? tag(t('Badge_BedrockPartial'), '#B07A2B') : '') + (T.exp ? tag(t('Badge_Experimental'), '#B07A2B', 'beaker_filled') : '') + '</span></span></button>';
  };
  const typeCards = (sel, a) => '<div class="tg0">' + t('Cs_TypeGroupJava') + '</div><div class="types" role="radiogroup" aria-label="' + t('Cs_Software') + '">' + Object.keys(TYPES).map(k => typeCard(k, k === sel, a)).join('') + '</div>';
  const radio = (k, on, v, label) => '<label class="rd"><input type="radio" name="' + k + '" data-k="' + k + '" value="' + v + '"' + (on ? ' checked' : '') + '><span>' + label + '</span></label>';
  const num = (k, v, name, step) => '<span class="num">' + input(k, v, '', 'inputmode="numeric" aria-label="' + esc(name) + '"') + '<button type="button" data-a="' + step + ':1" aria-label="+">' + ic('chevron_up') + '</button><button type="button" data-a="' + step + ':-1" aria-label="-">' + ic('chevron_down') + '</button></span>';
  const browse = () => btn(t('Browse'), 'inapp');
  const select = (k, list, v) => '<select class="in" data-k="' + k + '" aria-label="' + esc(k) + '">' + list.map((x, i) => '<option value="' + esc(Array.isArray(x) ? x[0] : x) + '"' + ((Array.isArray(x) ? x[0] : x) == v ? ' selected' : '') + '>' + esc(Array.isArray(x) ? x[1] : x) + '</option>').join('') + '</select>';
  const check = (k, on, label, hint, dis) => '<label class="ck' + (dis ? ' dis' : '') + '"><input type="checkbox" data-k="' + k + '"' + (on ? ' checked' : '') + (dis ? ' disabled' : '') + '><span>' + esc(label) + (hint ? '<small>' + esc(hint) + '</small>' : '') + '</span></label>';

  function newView(){
    const n = ui.nw, steps = '<header class="nh"><dm-h2>' + t('New_Title') + '</dm-h2><span class="step' + (n.step === 1 ? ' on' : '') + '">' + t('New_StepOrigin') + '</span><span class="step' + (n.step === 2 ? ' on' : '') + '">' + t('New_StepDetails') + '</span></header>';
    const card = (a, i, h, d) => '<button type="button" class="org" data-a="' + a + '"><i>' + ic(i) + '</i><b>' + t(h) + '</b><small>' + t(d) + '</small>' + ic('arrow_right') + '</button>';
    if (n.step === 1) return steps + '<div class="orgs">' + card('origin:make', 'sparkle', 'New_CreateTitle', 'New_CreateDesc') + card('origin:add', 'folder_open', 'New_AddTitle', 'New_AddDesc') + card('origin:pack', 'box', 'New_PackTitle', 'New_PackDesc') + '</div><footer class="nf"><s></s>' + btn(t('Cancel'), 'newno') + '</footer>';
    const add = n.mode === 'add', T = TYPES[n.type], P = PACKS.find(x => x.id === n.pack);
    if (n.mode === 'pack' && !P) return steps + '<dm-h4>' + t('Pack_Title') + '</dm-h4><div class="scr packs pad1" data-s="packs">' + packPicker(PACKS) + '</div><footer class="nf">' + btn(t('New_Back'), 'newback', 'arrow_left') + '<s></s>' + btn(t('Cancel'), 'newno') + '</footer>';
    const plug = T.fam === 'Plugins', used = S.servers.map(x => x.port).sort().join(', ');
    return steps + '<div class="scr nb" data-s="new"><div><label class="fl">' + t('Cs_Name') + input('nw.name', n.name, t('Cs_NamePlaceholder')) + '</label>' + (n.err ? '<small class="bad">' + esc(n.err) + '</small>' : '') +
      '<div class="fl">' + t(add ? 'Cs_ExistingFolder' : 'Cs_ParentFolder') + '<span class="line"><input class="in" readonly aria-label="' + t(add ? 'Cs_ExistingFolder' : 'Cs_ParentFolder') + '" value="' + esc(add ? 'D:\\' + o('oldFolder') : 'D:\\Minecraft') + '">' + browse() + '</span></div>' +
      (add ? '<div class="c found">' + ic('checkmark_circle') + '<span><b>' + o('found') + '</b><small>Paper 26.2 · ' + t('Cs_DetectedPortFmt', n.port) + ' · ' + t('Cs_DetectedWorld') + '</small></span></div>' :
      P ? '<div class="c hd">' + packIcon(P) + '<div><b>' + esc(o(P.id)) + '</b><small>' + packFacts(P) + '</small></div><s></s>' + btn(t('Pack_Change'), 'pack:') + '</div><label class="fl">' + t('Pack_VersionLabel') + select('nw.pv', P.v.map((v, i) => [v, v + (i ? '' : ' (' + t('Pack_Recommended') + ')')]), n.pv) + '</label>' :
      '<div class="sw0">' + t('Cs_Software') + typeCards(n.type, 'ntype') + '</div><div class="fl">' + t('Cs_Version') + '<span class="line">' + select('nw.ver', VERSIONS, n.ver) + check('nw.snap', n.snap, t('Cs_Snapshots')) + '</span></div><label class="fl">' + t('Cs_Seed') + input('nw.seed', n.seed, t('Cs_SeedPlaceholder')) + '</label><small>' + t('Cs_SeedNote') + '</small>') + '</div>' +
      '<div><div class="c"><b>' + t('New_GroupResources') + '</b><div class="fl">' + t('Port') + num('nw.port', n.port, t('Port'), 'nport') + '</div><div class="fl">' + t('Sset_RamTitle') + '<span class="rds">' + radio('nw.mem', !+n.mem, 0, t('Mem_ModeAutomatic')) + radio('nw.mem', +n.mem, 1, t('Mem_ModeManual')) + '</span></div>' +
      (+n.mem ? '<div class="line two"><div class="fl">' + t('Cs_RamMin') + num('nw.rmin', n.rmin || 2, t('Cs_RamMin'), 'nmin') + '</div><div class="fl">' + t('Cs_RamMax') + num('nw.rmax', n.rmax || 4, t('Cs_RamMax'), 'nmax') + '</div></div>' : '') + '<small class="hi">' + t('Msg_PortsInUseByServers', used) + '</small><small>' + t('Cs_PortNote') + '</small></div>' +
      '<div class="c"><b>' + t('New_GroupPlayers') + '</b>' + check('nw.bed', T.bed && n.bed, t('Crossplay_Check'), T.bed ? '' : t(n.type === 'Vanilla' ? 'Crossplay_UnsupportedVanilla' : 'Crossplay_Unsupported'), !T.bed) + check('nw.mv', plug && n.mv, t('MultiVersion_Check'), plug ? '' : t('MultiVersion_Unsupported'), !plug) + check('nw.hyd', n.type === 'Fabric' && n.hyd, t('Hydraulic_Check'), n.type === 'Fabric' ? '' : t('Hydraulic_Unsupported'), n.type !== 'Fabric') + '</div>' +
      '<div class="c"><b>' + t('New_GroupAfter') + '</b>' + check('nw.use', n.use, t('Cs_UsePlayit')) + check('nw.playit', n.use && n.playit, t('Cs_AutoCreateTunnel'), '', !n.use) + check('nw.auto', n.auto, t('Cs_AutoStart')) + '</div></div></div>' +
      (n.busy ? '<div class="busy"><b>' + t('Cs_Creating') + '</b>' + progress + '</div>' : '') + '<footer class="nf">' + btn(t('New_Back'), 'newback', 'arrow_left') + '<s></s>' + check('nw.eula', n.eula, t('Eula_Accept')) + btn(t('Cancel'), 'newno') + btn(t(add ? 'Cs_AddButton' : 'Cs_CreateButton'), 'create', 'add', 'pri', n.busy || !n.eula ? 'disabled' : '') + '</footer>';
  }

  function cfgRow(s, r){
    const v = cfgOf(s, r[1], r[3]), k = r[1], text = '<div><b>' + t(k) + '</b>' + (r[2] && r[0] !== 'under' ? '<small>' + t(r[2]) + '</small>' : '') + '</div>';
    if (r[0] === 'note') return '<small>' + t(k) + '</small>';
    const needs = typeof r[4] === 'string' ? r[4] : '', off = needs && (TYPES[needs] ? s.type !== needs : !+cfgOf(s, needs, 0));
    const tg = () => toggle(+v && !(off && TYPES[needs]), 'cset:' + k + ':' + r[3], t(k), off);
    if (r[0] === 'under') return '<div class="set">' + text + tg() + '</div>' + (off && TYPES[needs] ? '' : '<small>' + t(r[2]) + '</small>') + (r[5] && (off || !TYPES[needs]) ? '<small class="warn">' + t(r[5]) + '</small>' : '');
    return '<div class="set">' + text + (r[0] === 'tog' ? tg() : r[0] === 'sel' ? select('c.' + k, r[4].map((x, i) => [i, t(x)]), v) : num('c.' + k, v, t(k), 'step:' + k + ':' + r[3])) + '</div>';
  }

  // The two lines of the server list as they stand in the draft, with their colour and formats.
  function look(s){
    const c = codes(s.motd[0]), st = ui.draft.st || { c: c[1] || '7', f: [...c.slice(2).replace(/§/g, '')].filter(x => FMT[x]) }, pre = '§' + st.c + st.f.map(x => '§' + x).join('');
    return { st, l: [0, 1].map(i => { const k = 'm' + (i + 1); return ui.draft.st || k in ui.draft ? pre + cfgOf(s, k, plain(s.motd[i])) : s.motd[i]; }) };
  }

  function cfgView(s){
    const p = CFG[ui.page], dirty = Object.keys(ui.draft).length;
    const nav = Object.keys(CFG).map(k => (CFG[k].g ? '<small>' + t(CFG[k].g) + '</small>' : CFG[k].gap ? '<s></s>' : '') + '<button type="button" class="pg' + (k === ui.page ? ' on' : '') + '" data-a="cfg:' + k + '">' + ic(CFG[k].ic) + '<span>' + t(CFG[k].n) + '</span></button>').join('');
    const card = x => '<div class="c">' + x + '</div>', set = (k, d, ctl) => '<div class="set"><div><b>' + t(k) + '</b>' + (d ? '<small>' + d + '</small>' : '') + '</div>' + (ctl || '') + '</div>';
    const field = (k, d, ph, extra) => card(set(k, d ? t(d) : '') + '<span class="line">' + input('c.' + k, cfgOf(s, k, ''), ph) + (extra || '') + '</span>');
    let body = (p.cards || []).map(c => card(c.map(r => cfgRow(s, r)).join(''))).join('');
    if (p.intro) body = '<small class="hi">' + t(p.intro) + '</small>' + body;
    if (ui.page === 'look') {
      const m = look(s), st = m.st, fmt = (f, i, k) => '<button type="button" class="b sq' + (st.f.includes(f) ? ' lit' : '') + '" data-a="mfmt:' + f + '" aria-pressed="' + st.f.includes(f) + '" ' + tip(t(k)) + '>' + ic(i) + '</button>';
      const pic = cfgOf(s, 'pic', s.pic || (s.grass ? 'grass_side' : ''));
      body = card('<b>' + t('Look_Preview') + '</b>' + '<div class="mcl"><div class="face">' + (pic ? '<img src="' + mc(pic) + '" alt="">' : ic('server')) + '</div><div class="mct"><b>' + esc(cfgOf(s, 'name', s.name)) + '</b><span>' + badge(s.type) + '<small>' + s.ver + '</small></span><p data-pv>' + motd(m.l[0]) + '<br>' + motd(m.l[1]) + '</p></div><div class="ping"><em>' + s.players.length + '/' + s.max + '</em><span class="bars on"><i></i><i></i><i></i><i></i><i></i></span></div></div>') +
        '<div class="c pic"><div class="face">' + (pic ? '<img src="' + mc(pic) + '" alt="">' : ic('server')) + '</div><div><b>' + t('Look_Image') + '</b><small>' + t('Look_ImageDesc') + '</small><span class="line">' + btn(t('Look_ChangeImage'), 'pic') + btn(t('Look_RemoveImage'), 'pic:0', 0, '', pic ? '' : 'disabled') + '</span></div></div>' +
        card(set('Look_Name', t('Look_NameDesc')) + input('c.name', cfgOf(s, 'name', s.name), t('Look_Name'))) +
        card(set('Look_Motd', t('Look_MotdDesc')) + '<div class="fmt"><span class="cols">' + Object.keys(MC).map(c => '<button type="button" class="col' + (st.c === c ? ' on' : '') + '" style="background:' + MC[c] + '" data-a="mcol:' + c + '" aria-label="§' + c + '"></button>').join('') + '</span>' + fmt('l', 'text_bold', 'Look_Bold') + fmt('o', 'text_italic', 'Look_Italic') + fmt('n', 'text_underline', 'Look_Underline') + fmt('m', 'text_strikethrough', 'Look_Strike') + '<button type="button" class="b sq" data-a="mclr" ' + tip(t('Look_ClearFormat')) + '>' + ic('clear_formatting') + '</button></div>' +
          '<label class="fl s">' + t('Look_Line1') + input('c.m1', cfgOf(s, 'm1', plain(s.motd[0])), t('Look_Line1')) + '</label><label class="fl s">' + t('Look_Line2') + input('c.m2', cfgOf(s, 'm2', plain(s.motd[1])), t('Look_Line2')) + '</label>') +
        (s.state !== 'off' ? '<div class="c warnc">' + t('Look_AppliesOnRestart') + '</div>' : '');
    }
    if (ui.page === 'world') body = card(set('Cfg_Seed', '<span class="mono">' + esc(s.seed) + '</span>', btn(t('Copy'), 'copy:' + s.seed) + '<a class="b" target="_blank" rel="noopener" href="https://www.chunkbase.com/apps/seed-map#seed=' + encodeURIComponent(s.seed) + '" ' + tip(t('Cfg_SeedMapTip')) + '>' + t('Cfg_SeedMap') + '</a>')) + body;
    if (ui.page === 'net') body = netTest(s) + body;
    if (ui.page === 'perf') { const man = +cfgOf(s, 'mem', 0); body = card(set('Sset_RamTitle', t('Sset_RamDesc')) + '<span class="rds">' + radio('c.mem', !man, 0, t('Mem_ModeAutomatic')) + radio('c.mem', man, 1, t('Mem_ModeManual')) + '</span>' + (man ? ['Cs_RamMin', 'Cs_RamMax'].map((k, i) => set(k, '', num('c.' + k, cfgOf(s, k, i ? 6 : 2), t(k), 'step:' + k + ':' + (i ? 6 : 2)))).join('') : '<small>' + t('Mem_PlanNowFmt', '4 GB', family(s) === 'Mods' ? t('Mem_ReasonModsFmt', s.installed.length) : t('Mem_ReasonNoMods')) + '</small>')) + (jar(s) ? field('Ae_Java', 'Sset_JavaDesc', t('Ae_JavaPlaceholder'), browse()) : ''); }
    if (ui.page === 'adv') body = field('Ae_Folder', 'Sset_FolderDesc', '', browse()) + field('Ae_Jar', '', 'server.jar') + field('Ae_ExtraArgs', '', '-XX:+UseG1GC') + card(set('Cfg_HistoryTitle', t('Cfg_HistorySizeFmt', s.known.length ? '1,2 MB' : '0 B'), btn(t('Cfg_HistoryClear'), 'forget', 0, 'danger', s.known.length ? '' : 'disabled')));
    if (ui.page === 'alerts') { const own = +cfgOf(s, 'Notif_UseCustom', 0), on = +cfgOf(s, 'Notif_Enabled', 1); body = card(set('Notif_UseCustom', '', toggle(own, 'cset:Notif_UseCustom:0', t('Notif_UseCustom')))) + card(set('Notif_Enabled', '', toggle(on, 'cset:Notif_Enabled:1', t('Notif_Enabled'), !own)) + '<div class="cks">' + NOTIF.map(k => check('c.' + k, +cfgOf(s, k, 1), t(k), '', !own || !on)).join('') + '</div>'); }
    if (ui.page === 'loader') body = card(set('Loader_Section', t('Loader_CurrentFmt', s.type, s.ver))) + card(set('Loader_Title', t('Loader_Intro')) + typeCards(ui.ltype || s.type, 'ltype') + '<div class="fl s">' + t('Cs_Version') + '<span class="line">' + select('lver', VERSIONS, ui.lver || s.ver) + check('lsnap', ui.lsnap, t('Cs_Snapshots')) + '</span></div><small>' + t('Loader_Kept') + '</small>' + (ui.lbusy ? '<b>' + t('Loader_Installing') + '</b>' + progress : '') +
      '<div>' + btn(t('Loader_InstallButton'), 'loader', 0, 'pri', ui.lbusy || (!ui.ltype || ui.ltype === s.type) && (!ui.lver || ui.lver === s.ver) ? 'disabled' : '') + '</div>');
    if (ui.page === 'disk') {
      const size = g => g >= 1 ? dec(g, 1) + ' GB' : Math.round(g * 1000) + ' MB', d = s.disk, P = [[t('Disk_WorldLong'), 'ok', d[0]], [t('Disk_BackupsFmt', s.backups.length), 'info', d[1]], [t(family(s) === 'Mods' ? 'Mods' : 'Plugins'), 'warn', d[3] * .3], [t('Disk_LogsLong'), 'bad', d[2]], [t('Disk_OtherLong'), '', d[3] * .7]], tot = d.reduce((a, b) => a + b, 0);
      body = '<div class="c dsk"><div class="set"><div><strong>' + size(tot) + '</strong><small>' + t('Disk_MeasuredFmt', ui.dsk || clock().slice(0, 5)) + '<br>' + esc(cfgOf(s, 'Ae_Folder', '')) + '</small></div>' + btn(t('Disk_Measure'), 'dsk', 'arrow_clockwise') + btn(t('Disk_OpenFolder'), 'inapp', 'folder_open') + '</div><div class="diskbar">' + P.map(x => '<i class="q ' + x[1] + '" style="flex:' + x[2] / tot + '"></i>').join('') + '</div>' + P.map(x => '<div class="dl0"><i class="q ' + x[1] + '"></i><span>' + x[0] + '</span><b>' + size(x[2]) + '</b><small>' + Math.round(x[2] / tot * 100) + ' %</small></div>').join('') + '</div>';
    }
    return '<header class="ch">' + '<button type="button" class="b" data-a="cfgback" ' + tip(t('Sset_Back')) + '>' + ic('arrow_left') + '</button><div class="face">' + face(s) + '</div><div><small>' + t('Cfg_Title') + '</small><b>' + esc(s.name) + '</b></div><s></s><span class="pill">' + dot(s) + stateOf(s) + '</span></header>' +
      '<div class="cfg"><nav class="scr" data-s="cnav">' + nav + '</nav><div class="cpg"><dm-h3>' + t(p.n) + '</dm-h3><small>' + t(p.h) + '</small><div class="scr rows" data-s="cfg-' + ui.page + '">' + body + '</div></div></div>' +
      (dirty ? '<footer class="save"><span>' + t(s.state === 'off' ? 'Sset_Unsaved' : 'Sset_UnsavedRestart') + '</span>' + btn(t('Sset_Discard'), 'discard') + btn(t('Save'), 'save', 0, 'pri') + '</footer>' : '');
  }

  function netTest(s){
    const n = ui.net || 0, up = s.state === 'on', st = [['Net_StepLocal', up ? 'Net_LocalGood' : 'Net_LocalOff', up ? 'Net_LocalGoodDetail' : 'Net_LocalOffDetail', 1, up], ['Net_StepInternet', 'Net_InternetGood', '', 12, 1], ['Net_StepTunnel', s.addr ? 'Net_TunnelGood' : 'Net_NoTunnel', s.addr ? 'Net_TunnelGoodDetail' : 'Net_NoTunnelDetail', 44, s.addr]];
    return '<div class="c"><div class="set"><div><b>' + t('Net_Title') + '</b><small>' + t('Net_Intro') + '</small></div>' + btn(t(n > 0 && n < 4 ? 'Net_Testing' : n ? 'Net_Repeat' : 'Net_Run'), 'nettest', 'play', 'pri', n > 0 && n < 4 ? 'disabled' : '') + '</div>' +
      st.map((x, i) => { const done = n > i + 1; return '<div class="stp"><i class="' + (done ? x[4] ? 'ok' : 'warn' : n === i + 1 ? 'spin' : '') + '">' + ic(done ? x[4] ? 'checkmark_circle' : 'warning' : n === i + 1 ? 'arrow_sync' : 'circle') + '</i><span><b>' + t(x[0]) + '</b><small>' + (done ? t(x[1]) + (x[2] ? '. ' + t(x[2]) : '') : t(n === i + 1 ? 'Net_Measuring' : 'Net_Waiting')) + '</small></span>' + (done && x[4] ? '<b class="ok">' + x[3] + ' ms</b>' : '') + '</div>'; }).join('') + '</div>';
  }

  function tunnelsView(){
    const used = {}, by = p => S.servers.find(s => s.port === p);
    S.tunnels.forEach(x => { (used[x.port] = used[x.port] || []).push(x); });
    const issue = x => !by(x.port) ? 'Tun_Hint_Orphan' : used[x.port].length > 1 ? 'Tun_Hint_Duplicate' : '';
    const fixes = S.tunnels.filter(x => !by(x.port)).map(x => [t('Tun_Fix_OrphanFmt', x.name), btn(t('Tun_Fix_Delete'), 'tundelyes:' + x.id)])
      .concat(Object.values(used).filter(l => l.length > 1 && by(l[0].port)).map(l => [t('Tun_Fix_DuplicateFmt', l[l.length - 1].addr, by(l[0].port).name), btn(t('Tun_Fix_Delete'), 'tundelyes:' + l[l.length - 1].id)]))
      .concat(S.servers.filter(s => !used[s.port]).map(s => [t('Tun_Fix_CreateJavaFmt', s.name, s.port), btn(t('Tun_Fix_Create'), 'mktun:' + s.id)]));
    const reg = [['Frankfurt', 44], ['London', 51], ['Warsaw', 63], ['New York', 118], ['Dallas', 147], ['São Paulo', 214], ['Singapore', 251]];
    const on = S.linked, live = on && !S.agentOff;
    const agent = (ok, name, how, text, extra) => '<div class="ag' + (ok < 0 ? ' dim' : '') + '"><i class="dot ' + (ok > 0 ? 'ok' : ok < 0 ? 'ring' : 'warn') + '"></i><span><b>' + t(name) + '</b> <small>' + t(how) + '</small><p>' + t(text) + '</p></span>' + (extra || '') + '</div>';
    const act = (a, i, label) => '<button type="button" class="ghost" data-a="' + a + '" ' + tip(label) + '>' + ic(i) + '</button>';
    const twin = x => used[x.port].length > 1 && by(x.port) && x.name !== by(x.port).name;
    if (ui.pops) return '<div class="page scr" data-s="pops"><div class="hd ph">' + '<button type="button" class="b sq" data-a="pops" ' + tip(t('PlayNet_BackTip')) + '>' + ic('arrow_left') + '</button><div><dm-h2>' + t('PlayNet_Title') + '</dm-h2><small>' + t('PlayNet_Subtitle') + '</small></div><s></s>' + btn(t('PlayNet_Measure'), 'nop', 'arrow_sync') + btn(t('PlayNet_CopyTest'), 'copy:https://ping.playit.gg', 'copy') + '</div><div class="c pops">' +
      reg.map((r, i) => '<div><i class="dot ok"></i><span>' + r[0] + (i ? '' : ' <em class="tag ok">' + t('PlayNet_YourRegion') + '</em>') + '</span><i class="fill"><u style="width:' + r[1] / 2.6 + '%"></u></i><small>' + r[1] + ' ms</small></div>').join('') + '</div><small class="legal">' + t('PlayNet_Footnote') + '</small></div>';
    return '<div class="page scr" data-s="tun"><div class="hd ph"><div><dm-h2>' + t('Nav_Tunnels') + '</dm-h2><small>' + t('Tun_Subtitle') + '</small></div><s></s><small>' + t('Tun_LastReadFmt', ui.read || clock().slice(0, 5)) + '</small><button type="button" class="b sq" data-a="tread" ' + tip(t('Tun_Refresh')) + '>' + ic('arrow_sync') + '</button><a class="b" target="_blank" rel="noopener" href="https://playit.gg/account/tunnels" title="' + t('Tun_OpenWebTip') + '">' + ic('open') + '<span>playit.gg</span></a></div>' +
      '<div class="c acc"><div class="hd"><i class="dot ' + (on ? 'ok' : 'off') + '"></i><b>' + t('Tun_Account') + '</b><span class="ring' + (on ? ' ok' : '') + '">' + t(on ? 'Pa_Head_Active' : 'Pa_Head_None') + '</span></div>' +
      agent(live ? 1 : 0, 'Pa_App_Name', 'Pa_App_How', on ? 'Pa_App_Running' : 'Pa_App_None', on ? btn(t('Pa_Act_ChangeCode'), 'inapp') + btn(t('Pk_Disconnect'), 'link') : btn(t('Pa_Act_Connect'), 'link', 0, 'pri')) + agent(-1, 'Pa_Inst_Name', 'Pa_Inst_How', 'Pa_Inst_None') + '</div>' +
      (on ? '<div class="c fx"><div class="hd"><b>' + t('Tun_Fix_Title') + '</b><s></s><small><i class="dot ' + (fixes.length ? 'warn' : 'ok') + '"></i>' + (fixes.length ? t('Tun_Summary_ProblemsFmt', fixes.length) : t('Tun_Summary_Ok')) + '</small></div>' + fixes.map(f => '<div class="row"><em class="warn">' + ic('warning') + '</em><span>' + esc(f[0]) + '</span>' + f[1] + '</div>').join('') + '</div>' +
      '<div class="c nr"><i class="dot ok"></i><b>' + t('PlayNet_Title') + '</b><small>' + o('netText') + '</small><s></s><button type="button" class="b" data-a="pops">' + t('PlayNet_Open') + ic('chevron_right') + '</button></div>' +
      '<div class="c tt"><div class="tr th"><span></span>' + ['Name', 'Address', 'Type', 'Port', 'Server', 'Agent'].map(k => '<span>' + t({ Name: 'Tun_ColName', Address: 'Tun_ColAddress', Type: 'Tun_ColType', Port: 'Tun_ColPort', Server: 'Tun_ColServer', Agent: 'Tun_ColAgent' }[k]) + '</span>').join('') + '<span></span></div>' + (S.tunnels.length ? S.tunnels.map(x => {
        const w = x.paused ? 'Tun_Hint_Disabled' : issue(x), del = ui.tdel === x.id, sv = by(x.port);
        return '<div class="tr' + (w ? ' w' : '') + '"><i class="dot ' + (w ? 'warn' : 'ok') + '"></i><span>' + (ui.tren === x.id ? '<form data-f="tren">' + input('tname', ui.tname, t('Tun_ColName')) + '</form>' : esc(x.name)) + (twin(x) ? '<br><button type="button" class="b use" data-a="tuse:' + x.id + '">' + t('Tun_UseNameFmt', esc(sv.name)) + '</button>' : '') + '</span><span class="ad">' + x.addr + '</span><span class="dim">TCP</span><span class="dim">' + x.port + '</span><span>' + esc((sv || { name: t('Tun_NoServer') }).name) + '</span><span class="dim">—</span><span class="ac">' +
          (del ? btn(t('Tun_Fix_Delete'), 'tundelyes:' + x.id, 0, 'danger') + btn(t('Cancel'), 'tundel:0') : act('copy:' + x.addr, 'copy', t('Copy')) + act('tunren:' + x.id, 'edit', t('Tun_RenameTip')) + act('tunpause:' + x.id, x.paused ? 'play' : 'pause', o(x.paused ? 'resume' : 'pause')) + act('tundel:' + x.id, 'delete', t('Tun_Fix_Delete'))) + '</span>' + (w ? '<small class="warn">' + t(w) + '</small>' : '') + '</div>';
      }).join('') : '<p class="empty">' + t('Tun_Empty') + '</p>') + '</div>' : '<small class="hi">' + t('Pk_SettingsDesc') + '</small>') + '<small class="legal">' + t('Pk_Disclaimer') + '</small></div>';
  }

  const KIND = { security: ['News_KindSecurity', 'bad'], feature: ['News_KindFeature', 'ok'], improvement: ['News_KindImprovement', 'ok'], fix: ['News_KindFix', 'info'] };
  const tags = l => Object.keys(KIND).filter(k => l.includes(k)).map(k => '<span class="tag ' + KIND[k][1] + '">' + t(KIND[k][0]) + '</span>').join('');
  function newsView(){
    const date = x => new Date(x.date + 'T12:00').toLocaleDateString(D.locale, { day: 'numeric', month: 'short', year: 'numeric' }), F = { all: 'News_FilterAll', rel: 'News_FilterReleases', fix: 'News_FilterFixes', sec: 'News_FilterSecurity' };
    const has = { all: () => 1, rel: k => k === 'feature' || k === 'improvement', fix: k => k === 'fix', sec: k => k === 'security' }[ui.nf], list = D.news.map((x, i) => i).filter(i => D.news[i].notes.some(m => has(m.kind)));
    const at = list.includes(ui.news) ? ui.news : list[0], n = D.news[at], kinds = n ? n.notes.map(m => m.kind) : [], tech = ui.ntab === 'tech';
    // The two tabs of the app: what changed, with its pictures, and for each file what, how and why.
    const REPO = 'https://github.com/JuanP-G/MC-ServerLauncher/', link = (url, text) => '<a class="lk" href="' + url + '" target="_blank" rel="noopener">' + esc(text) + '</a>';
    const pic = (p, alt) => '<img src="' + BASE + 'demo/news/' + p[0] + '" width="' + p[1] + '" height="' + p[2] + '" alt="' + esc(alt) + '" loading="lazy" draggable="false">';
    const media = m => '<figure>' + (m.after ? '<div class="cmp">' + pic(m.src, t('News_Before')) + '<div>' + pic(m.after, t('News_After')) + '</div><b>' + t('News_Before') + '</b><b>' + t('News_After') + '</b><i></i><input type="range" min="0" max="100" value="50" data-cmp aria-label="' + t('News_BeforeAfterHelp') + '"></div>' : pic(m.src, m.text)) + '<figcaption>' + esc(m.text) + '</figcaption></figure>';
    const parts = x => '<dm-h5>' + esc(x[0]) + '</dm-h5><p>' + esc(x[1]) + '</p>';
    const summary = m => '<section><dm-h4>' + tags([m.kind]) + ' ' + esc(m.title) + '</dm-h4><small>' + m.areas.map(x => t(x)).join(' · ') + '</small><p>' + esc(m.text) + '</p>' + (m.media || []).map(media).join('') + (m.body || []).map(parts).join('') +
      (m.steps ? '<dm-h5>' + esc(m.steps[0]) + '</dm-h5><ol>' + m.steps[1].map(x => '<li>' + esc(x) + '</li>').join('') + '</ol>' : '') + (m.call ? '<div class="c call"><b>' + t(m.call[0] === 'important' ? 'News_CalloutImportant' : 'News_CalloutNote') + '</b><p>' + esc(m.call[1]) + '</p></div>' : '') + '</section>';
    const change = c => '<div class="c chg"><div class="cf"><code>' + esc(c[0]) + '</code><u' + (c[1] ? ' class="new"' : '') + '>' + t(c[1] ? 'News_ChangeNew' : 'News_ChangeModified') + '</u></div><dl>' + ['News_ChangeWhat', 'News_ChangeHow', 'News_ChangeWhy'].map((k, i) => '<dt>' + t(k) + '</dt><dd>' + esc(c[3 + i]) + '</dd>').join('') + '</dl><div>' + link(REPO + 'blob/v' + n.version + '/' + c[0], t('News_ViewFile')) + (c[2] ? link(REPO + 'pull/' + c[2] + '/files', t('News_ViewChangeFmt', c[2])) : '') + '</div></div>';
    const technical = m => '<section><dm-h4>' + esc(m.title) + '</dm-h4>' + (m.prs ? '<div class="prs"><small>' + t('News_PullRequests') + '</small>' + m.prs.map(x => link(REPO + 'pull/' + x, '#' + x)).join('') + '</div>' : '') + m.code.map(change).join('') + '</section>';
    return '<div class="page"><div class="hd ph"><div><dm-h2>' + t('Whatsnew_Title') + '</dm-h2><small>' + t('News_Subtitle') + '</small></div><s></s>' + btn(t('News_MarkAllRead'), 'readall', 0, '', D.news.every((_, i) => S.read[i]) ? 'disabled' : '') + btn(t('News_FilterButton'), 'nfilt', 'filter', ui.nfo ? 'lit' : '') + '</div>' +
      (ui.nfo ? '<div class="chips">' + Object.keys(F).map(k => '<button type="button" class="chip' + (ui.nf === k ? ' on' : '') + '" data-a="nf:' + k + '">' + t(F[k]) + '</button>').join('') + '</div>' : '') + '<div class="news"><div class="scr" data-s="nl"><dm-h4>' + ic('tag') + t('News_VersionsTitle') + '</dm-h4>' +
      list.map(i => { const x = D.news[i]; return '<button type="button" class="nw' + (i === at ? ' on' : '') + '" data-a="news:' + i + '"><b>' + (S.read[i] ? '' : '<i class="dot info"></i>') + esc(x.title) + '</b><span>' + tags(x.notes.map(m => m.kind)) + '</span><small><em>' + x.version + '</em> · ' + date(x) + '</small></button>'; }).join('') + '</div>' +
      (n ? '<article class="c scr" data-s="na' + at + ui.ntab + '"><header class="' + (kinds.includes('security') ? 'sec' : kinds.includes('feature') ? 'fea' : '') + '">' + tags(kinds) + '<small>' + n.version + ' · ' + date(n) + '</small><dm-h3>' + esc(n.title) + '</dm-h3></header><div class="ntabs" role="tablist">' + [['', 'News_TabSummary'], ['tech', 'News_TabTechnical']].map(x => '<button type="button" role="tab" aria-selected="' + ((ui.ntab || '') === x[0]) + '" class="' + ((ui.ntab || '') === x[0] ? 'on' : '') + '" data-a="ntab:' + x[0] + '">' + t(x[1]) + '</button>').join('') + '</div>' + (tech ? n.notes.filter(m => m.code).map(technical) : n.notes.map(summary)).join('') + '</article>' : '') + '</div></div>';
  }

  function settingsView(){
    const val = (k, d) => k in S.set ? S.set[k] : d, tg = (k, d, dis) => toggle(+val(k, d), 'sset:' + k + ':' + d, t(k), dis), card = x => '<div class="c">' + x + '</div>';
    const set = (h, d, ctl) => '<div class="set"><div><b>' + t(h) + '</b>' + (d ? '<small>' + t(d) + '</small>' : '') + '</div>' + (ctl || '') + '</div>', row = (h, ctl) => '<div class="row"><span>' + t(h) + '</span>' + ctl + '</div>';
    const color = (k, name) => '<div class="cr"><span>' + t(name) + '</span><input type="color" data-k="col.' + k + '" value="' + esc(S.colors[k]) + '" aria-label="' + esc(t(name)) + '"><input class="in" data-k="hex.' + k + '" value="' + esc(S.colors[k]) + '" aria-label="' + esc(t(name)) + ' #RRGGBB" maxlength="7" spellcheck="false"></div>';
    const on = +val('News_ShowTitle', 1), all = +val('Notif_Enabled', 1), hist = +val('History_Enabled', 1);
    const body = {
      general: () => card(set('Language', 'Settings_LangRestart', select('lang', D.langs, D.lang))) + card(set('Win_Section', 'Win_Intro') + row('Win_MinimizeToTray', tg('Win_MinimizeToTray', 1)) + row('Win_CloseToTray', tg('Win_CloseToTray', 0))) +
        card(set('Boot_TitleWindows', 'Boot_Desc', tg('Boot_TitleWindows', 0)) + '<div class="sub">' + row('Boot_Hidden', tg('Boot_Hidden', 1, !+val('Boot_TitleWindows', 0))) + '</div>') + card(set('Discord_Title', 'Discord_Desc', tg('Discord_Title', 1))) +
        card(set('Set_MemorySection', 'Set_DedicatedPcDesc') + row('Set_DedicatedPc', tg('Set_DedicatedPc', 0)) + '<small>' + t('Set_MemoryAgentDesc') + '</small>' + row('Set_MemoryAgent', tg('Set_MemoryAgent', 1))) + card(set('Upd_SettingsSection', 'Upd_BetasIntro') + row('Upd_ReceiveBetas', tg('Upd_ReceiveBetas', 0))) + card(set('Shortcut_Section', 'Shortcut_Intro', btn(t('Shortcut_Create'), 'inapp'))),
      notif: () => card(set('Notif_Enabled', 'Notif_Intro', tg('Notif_Enabled', 1))) + '<div class="c g2">' + NOTIF.map(k => row(k, tg(k, 1, !all))).join('') + '</div>',
      ads: () => card(set('News_ShowTitle', 'News_ShowDesc', tg('News_ShowTitle', 1))) + card(set('News_BadgeTitle', 'News_BadgeDesc', select('set.News_BadgeTitle', ['News_BadgeNumber', 'News_BadgeDot', 'News_BadgePulse', 'News_BadgeNone'].map((k, i) => [i, t(k)]), val('News_BadgeTitle', 0)))) + card(set('News_StripTitle', 'News_StripDesc', select('set.News_StripTitle', ['News_StripAll', 'News_StripTunnels', 'News_StripNone'].map((k, i) => [i, t(k)]), val('News_StripTitle', 0)))) +
        card(set('News_ToastTitle', 'News_ToastDesc', tg('News_ToastTitle', 1, !on))) + card(set('News_IncidentsTitle', 'News_IncidentsDesc', tg('News_IncidentsTitle', 1, !on)) + set('News_TipsTitle', 'News_TipsDesc', tg('News_TipsTitle', 1, !on))) + '<small>' + t('News_PrivacyNote') + '</small>',
      colors: () => card(set('Notif_Colors', 'Notif_ColorsIntro') + '<div class="g2">' + color('ok', 'Notif_LevelSuccess') + color('info', 'Notif_LevelInfo') + color('warn', 'Notif_LevelWarning') + color('bad', 'Notif_LevelError') + '</div>') + card(set('Console_Colors', 'Console_ColorsIntro') + '<div class="g2">' + color('chat', 'Console_ColorChat') + color('players', 'Console_ColorPlayers') + '</div>') + '<div class="line">' + btn(t('Notif_Test'), 'ntest') + btn(t('Notif_ResetColors'), 'colreset') + '</div>',
      players: () => card(set('History_Enabled', 'History_Intro', tg('History_Enabled', 1))) + card(row('History_RecordChat', tg('History_RecordChat', 1, !hist)) + row('History_MaxEvents', num('set.History_MaxEvents', val('History_MaxEvents', 500), t('History_MaxEvents'), 'snum:History_MaxEvents:500')) + row('History_RetentionDays', num('set.History_RetentionDays', val('History_RetentionDays', 90), t('History_RetentionDays'), 'snum:History_RetentionDays:90'))) + '<div class="c"><b>' + t('History_SizeFmt', '1,2 MB') + '</b><small>' + t('History_Privacy') + '</small><small>' + t('History_ClearWhere') + '</small></div>'
    }[ui.set]();
    return '<div class="page sets"><nav><dm-h2>' + t('Settings_Title') + '</dm-h2><small>' + t('Set_SavedLive') + '</small>' + Object.keys(SETTINGS).map(k => '<button type="button" class="pg' + (k === ui.set ? ' on' : '') + '" data-a="setp:' + k + '">' + ic(SETTINGS[k][0]) + '<span>' + t(SETTINGS[k][1]) + '</span></button>').join('') + '</nav><div class="scr rows" data-s="set-' + ui.set + '">' + body + '</div></div>';
  }

  function aboutView(){
    const g = 'https://github.com/JuanP-G/MC-ServerLauncher', link = (h, i, k) => '<a class="b" target="_blank" rel="noopener" href="' + h + '">' + ic(i) + '<span>' + t(k) + '</span></a>';
    return '<div class="page scr about" data-s="ab"><div class="hd"><img src="' + BASE + 'logo-80.webp" alt="" width="54" height="54"><div><dm-h2>MC Server Launcher</dm-h2><small>' + t('About_VersionFmt', D.news[0].version) + '</small></div></div><p>' + t('About_Tagline') + '</p><div class="c"><div class="hd"><div><b>' + t('Upd_SettingsSection') + '</b><small>' + (ui.upd === 2 ? t('Upd_UpToDateFmt', clock().slice(0, 5)) : ui.upd === 1 ? t('Upd_Checking') : o('updNever')) + '</small></div><s></s>' + btn(t('Upd_Check'), 'upd', 'arrow_sync', ui.upd === 1 ? 'spin' : '') + '</div></div><div class="hd links">' +
      link(g, 'code', 'About_Repo') + link(g + '/issues', 'bug', 'About_Issue') + link(g + '/releases', 'tag', 'About_Releases') + '<a class="b" href="#inicio">' + ic('globe') + '<span>' + t('About_Web') + '</span></a>' + link('https://discord.gg/zS6u7CPxh8', 'people', 'About_Discord') + '</div><dm-h4>' + t('About_BuiltOn') + '</dm-h4><div class="chips">' + ['Avalonia', '.NET 10', 'CommunityToolkit.Mvvm', 'FluentIcons', 'SkiaSharp', 'Temurin (Adoptium)', 'Modrinth', 'Paper', 'Purpur', 'Fabric', 'Forge', 'NeoForge', 'Geyser', 'Floodgate', 'Playit.gg'].map(x => '<b class="ty g">' + x + '</b>').join('') + '</div><small class="legal">' + t('About_Legal') + '</small><small class="legal">' + t('Pk_Disclaimer') + '</small></div>';
  }

  // ------------------------------------------------------------------ drawing
  /* The whole window is written again on every change, which keeps one way of drawing each thing. What
     the person was doing survives it: the scroll of each list and the box they were typing in. */
  let lastView = '';
  // A field without a name of its own is called, for a screen reader, by the text of its row.
  function nameFields(){
    root.querySelectorAll('[data-k][aria-label]').forEach(e => {
      if (e.getAttribute('aria-label') !== e.dataset.k) return;
      for (let row = e.parentElement; row && row !== root; row = row.parentElement) {
        const text = document.createTreeWalker(row, NodeFilter.SHOW_TEXT);
        while (text.nextNode()) {
          const n = text.currentNode;
          if (n.data.trim() && !n.parentElement.closest('select,button,option')) { e.setAttribute('aria-label', n.data.trim()); return; }
        }
      }
    });
  }

  function render(){
    const pos = {}, a = document.activeElement, held = a && root.contains(a) ? { k: a.dataset.k, a: a.dataset.a, s: a.selectionStart, e: a.selectionEnd } : null;
    const box = root.querySelector('.log'), atEnd = !box || box.scrollHeight - box.scrollTop - box.clientHeight < 40;
    root.querySelectorAll('[data-s]').forEach(e => { pos[e.dataset.s] = e.scrollTop; });
    const view = [ui.sec, ui.view, ui.sel, ui.tab, ui.page, ui.set, ui.player, ui.inv && 'invite'].join();
    root.innerHTML = rail() + '<div class="body v-' + ui.sec + (view === lastView ? '' : ' fresh') + '">' + { servers: serversView, tunnels: tunnelsView, news: newsView, settings: settingsView, about: aboutView }[ui.sec]() + '</div>' + '<div class="toasts" role="status">' + toasts.map(x => '<div>' + ic('checkmark_circle') + esc(x) + '</div>').join('') + '</div>';
    nameFields();
    paint();
    root.querySelectorAll('[data-s]').forEach(e => { if (view === lastView && pos[e.dataset.s]) e.scrollTop = pos[e.dataset.s]; });
    const now = root.querySelector('.log'); if (now && (atEnd || view !== lastView)) now.scrollTop = now.scrollHeight;
    lastView = view;
    if (held) {
      const e = held.k ? root.querySelector('[data-k="' + held.k + '"]') : held.a ? [...root.querySelectorAll('[data-a]')].find(x => x.dataset.a === held.a && !x.disabled) : null;
      if (e) { e.focus({ preventScroll: true }); if (held.k && held.s !== null && e.setSelectionRange && e.type === 'text') e.setSelectionRange(held.s, held.e); }
      else root.focus({ preventScroll: true });
    }
  }
  const VARS = { chat: '--chat', players: '--join', ok: '--ok', info: '--info', warn: '--warn', bad: '--bad' };
  function paint(){ Object.keys(VARS).forEach(k => root.style.setProperty(VARS[k], S.colors[k])); }
  let toasts = [];
  function toast(x){ toasts = toasts.concat(x).slice(-2); render(); later(2600, () => { toasts = toasts.filter(y => y !== x); render(); }); }

  // ------------------------------------------------------------------ actions
  const go = p => { Object.assign(ui, { view: '', del: 0, player: '', help: 0, draft: {}, ltype: '', lver: '', net: 0, packs: 0, pack: '', packed: 0, mod: '', tag: '', filt: 0, more: 0, pops: 0, inv: '', step: '' }, p); };
  const flash = (sel) => { const e = root.querySelector(sel); if (e) { e.classList.add('flash'); setTimeout(() => e.classList.remove('flash'), 1800); } };
  const freePort = () => { let p = 25565; while (S.servers.some(s => s.port === p)) p++; return p; };
  const bump = (o1, k, d, by) => { o1[k] = Math.max(0, (k in o1 ? +o1[k] || 0 : d) + by); };
  const ACT = {
    nop: () => {}, inapp: () => toast(o('inapp')), mod: v => { ui.mod = v; }, filt: () => { ui.filt = !ui.filt; }, tagf: v => { ui.tag = ui.tag === v ? '' : v; }, more: () => { ui.more = 1; },
    chk: () => { ui.chk = 1; later(1300, () => { ui.chk = 0; toast(o('upToDate')); }); }, tread: () => { ui.read = clock().slice(0, 5); toast(t('Tun_LastReadFmt', ui.read)); }, tuse: v => { const x = S.tunnels.find(y => y.id === +v); x.name = S.servers.find(y => y.port === x.port).name; },
    nfilt: () => { ui.nfo = !ui.nfo; }, nf: v => { ui.nf = v; }, ntab: v => { ui.ntab = v; }, ntest: () => toast(t('Notif_Test')), colreset: () => { Object.assign(S.colors, COLORS); }, snum: v => { const a = v.split(':'); bump(S.set, a[0], +a[1], +a[2] * (a[0] === 'History_MaxEvents' ? 50 : 10)); },
    nport: v => { ui.nw.port = Math.min(65535, Math.max(1, (+ui.nw.port || 25565) + +v)); }, nmin: v => bump(ui.nw, 'rmin', 2, +v), nmax: v => bump(ui.nw, 'rmax', 4, +v), dsk: () => { ui.dsk = clock().slice(0, 5); toast(t('Disk_MeasuredFmt', ui.dsk)); }, forget: () => { cur().known = []; },
    pic: v => { const L = ['grass_side', 'stone', 'oak_log', 'sand', 'gravel'], s = cur(), now = cfgOf(s, 'pic', s.pic || (s.grass ? 'grass_side' : '')); ui.draft.pic = v === '0' ? '' : L[(L.indexOf(now) + 1) % L.length]; },
    mcol: v => { ui.draft.st = { c: v, f: look(cur()).st.f }; }, mfmt: v => { const m = look(cur()).st; ui.draft.st = { c: m.c, f: m.f.includes(v) ? m.f.filter(x => x !== v) : m.f.concat(v) }; }, mclr: () => { ui.draft.st = { c: '7', f: [] }; },
    sec: v => go({ sec: v }), tab: v => { ui.tab = v; ui.player = ''; }, kind: v => { ui.kinds[v] = !ui.kinds[v]; },
    sel: v => go({ sel: +v, find: '' }), del: () => { go({ del: 1 }); }, delno: () => { ui.del = 0; },
    delyes: () => { const s = cur(); s.state = 'off'; S.servers = S.servers.filter(x => x !== s); go({ sel: (S.servers[0] || {}).id }); },
    start: () => start(cur()), stop: () => stop(cur()), restart: () => { const s = cur(); stop(s, () => start(s)); },
    clear: () => { cur().log = []; }, help: () => { ui.help = !ui.help; },
    fill: v => { ui.cmd = v + ' '; ui.noSuggest = 0; render(); const e = root.querySelector('[data-k=cmd]'); if (e && !e.disabled) { e.focus({ preventScroll: true }); e.setSelectionRange(99, 99); } return 1; },
    inv: v => { const s = cur(); ui.inv = v; ui.step = ''; if (!s.zip) { ui.zip = 0; later(1100, () => { ui.zip = s.zip = 1; render(); }); } else ui.zip = 1; },
    invno: () => { ui.inv = ''; ui.step = ''; }, invfor: v => { ui.inv = v; ui.step = ''; }, invby: v => { ui.step = v; },
    nohide: () => { cur().no = 0; },
    nofix: () => {
      const s = cur(), n = s.no; if (!n) return;
      if (n.why === 'mods') return ACT.inv('java');
      if (n.why === 'full') return ACT.cfg('game');
      if (n.why === 'white') command(s, 'whitelist add ' + n.who); else command(s, 'pardon ' + n.who);
      n.ok = 1; later(3500, () => join(s, n.who));
    },
    copy: v => { if (navigator.clipboard) navigator.clipboard.writeText(v).catch(() => {}); toast(o('copied')); },
    op: v => { const s = cur(); command(s, (s.ops.includes(v) ? 'deop ' : 'op ') + v); }, deop: v => command(cur(), 'deop ' + v), kick: v => command(cur(), 'kick ' + v), ban: v => command(cur(), 'ban ' + v),
    pardon: v => { const s = cur(); s.banned = s.banned.filter(x => x !== v); }, unwhite: v => { const s = cur(); s.white = s.white.filter(x => x !== v); }, white: () => { const s = cur(); s.whiteOn = !s.whiteOn; },
    player: v => { ui.player = v; },
    install: v => { const s = cur(); ui.inst = v; later(1300, () => { ui.inst = ''; s.installed.push({ slug: v, on: 1 }); toast(o('installed', (D.store[v] || {}).title || v)); }); },
    packs: v => { ui.packs = +v; ui.pack = ''; ui.packed = 0; },
    pack: v => { const p = PACKS.find(x => x.id === v); if (ui.view === 'new') { ui.nw.pack = v; if (p) { ui.nw.type = p.type; ui.nw.ver = p.ver; ui.nw.name = ui.nw.name || o(v); } } else ui.pack = v; },
    packadd: () => { const s = cur(), p = PACKS.find(x => x.id === ui.pack); ui.packing = 1; later(1900, () => { const own = s.installed.filter(i => !p.mods.includes(i.slug)).length; ui.packing = 0; ui.packed = own + 1; p.mods.forEach(m => { if (!s.installed.some(i => i.slug === m)) s.installed.push({ slug: m, on: 1 }); }); render(); }); },
    packok: () => { ui.packs = 0; ui.pack = ''; ui.packed = 0; },
    modon: v => { const m = cur().installed.find(i => i.slug === v); m.on = +!m.on; }, moddel: v => { const s = cur(); s.installed = s.installed.filter(i => i.slug !== v); },
    bk: v => { ui.bk = v; }, bkdel: v => { ui.bkdel = +v; }, bkdelyes: v => { const s = cur(); s.backups = s.backups.filter(b => b.id !== +v); },
    backup: () => { const s = cur(); ui.busyBk = 1; later(1500, () => { ui.busyBk = 0; addBackup(s, 'Backup_TriggerManual', 0); toast(t('Backup_Done')); }); },
    restore: () => { addBackup(cur(), 'Backup_TriggerBeforeRestore', 0); toast(o('restored')); },
    cfg: v => { if (ui.view !== 'cfg') go({ view: 'cfg' }); ui.page = v; }, cfgback: () => go({}), discard: () => { ui.draft = {}; },
    cset: v => { const a = v.split(':'); ui.draft[a[0]] = +!+cfgOf(cur(), a[0], +a[1]); },
    step: v => { const a = v.split(':'); ui.draft[a[0]] = Math.max(0, +cfgOf(cur(), a[0], +a[1]) + +a[2]); },
    save: () => {
      const s = cur(), d = ui.draft, lines = look(s).l; ui.draft = {}; ['st', 'pic', 'm1', 'm2'].forEach(k => { delete s.cfg[k]; });
      if (d.name) s.name = d.name; if ('pic' in d) { s.pic = d.pic; s.grass = 0; } if (d.st || 'm1' in d || 'm2' in d) s.motd = lines;
      if ('Cfg_MaxPlayers' in d) s.max = Math.max(1, +d.Cfg_MaxPlayers || 1); if ('Port' in d) s.port = d.Port = Math.min(65535, +d.Port || s.port); if ('Players_Whitelist' in d) s.whiteOn = !!d.Players_Whitelist;
      Object.assign(s.cfg, d); ['st', 'pic', 'm1', 'm2', 'name'].forEach(k => { delete s.cfg[k]; }); toast(o('saved'));
    },
    ltype: v => { ui.ltype = v; },
    loader: () => { const s = cur(), ty = ui.ltype || s.type, v = ui.lver || s.ver; ui.lbusy = 1; const run = () => later(1600, () => { ui.lbusy = 0; if (family(s) !== TYPES[ty].fam) s.installed = []; s.type = ty; s.ver = v; ui.ltype = ui.lver = ''; toast(o('typeDone', ty)); }); s.state === 'on' ? stop(s, run) : run(); },
    nettest: () => { if (ui.view !== 'cfg') go({ view: 'cfg' }); ui.page = 'net'; ui.net = 1; [1, 2, 3].forEach(i => later(i * 900, () => { if (ui.net === i) { ui.net = i + 1; render(); } })); },
    new: () => go({ view: 'new', nw: { step: 1 } }), newno: () => go({}), newback: () => { if (ui.nw.pack) ui.nw.pack = ''; else ui.nw = { step: 1 }; },
    origin: v => { ui.nw = { step: 2, mode: v, name: v === 'add' ? o('oldName') : '', type: v === 'add' ? 'Paper' : 'Vanilla', ver: VERSIONS[0], port: freePort(), use: 1, playit: 1, auto: 1, eula: 0, bed: 0, seed: '' }; },
    ntype: v => { ui.nw.type = v; },
    create: () => {
      const n = ui.nw; if (!n.name.trim()) { n.err = o('needName'); return; }
      n.err = ''; n.busy = 1;
      later(1700, () => {
        const add = n.mode === 'add', s = server({ name: n.name.trim(), type: add ? 'Paper' : n.type, ver: add ? '26.2' : n.ver, port: +n.port || freePort(), known: add ? ['Steve', 'Alex'] : [] });
        s.ramBase = TYPES[s.type].exp ? 0.2 : 1.9; if (n.seed) s.seed = n.seed; if (n.bed) s.cfg.Crossplay_Check = 1;
        if (n.pack) s.installed = PACKS.find(x => x.id === n.pack).mods.map(m => ({ slug: m, on: 1 }));
        S.servers.push(s); go({ sel: s.id, tab: 'console' }); if (n.use && n.playit) tunnelFor(s); render(); if (n.auto) start(s);
      });
    },
    mktun: v => tunnelFor(S.servers.find(s => s.id === +v)), pops: () => { ui.pops = !ui.pops; }, link: () => { S.linked = !S.linked; },
    tundel: v => { ui.tdel = +v; }, tundelyes: v => { const x = S.tunnels.find(y => y.id === +v); S.tunnels = S.tunnels.filter(y => y !== x); S.servers.forEach(s => { if (s.addr === x.addr) s.addr = ''; }); },
    tunren: v => { ui.tren = +v; ui.tname = S.tunnels.find(x => x.id === +v).name; render(); root.querySelector('[data-k=tname]').focus({ preventScroll: true }); return 1; }, tunpause: v => { const x = S.tunnels.find(y => y.id === +v); x.paused = !x.paused; },
    news: v => { ui.news = +v; S.read[v] = 1; }, readall: () => { D.news.forEach((_, i) => { S.read[i] = 1; }); },
    setp: v => { ui.set = v; }, sset: v => { const a = v.split(':'), k = a[0]; S.set[k] = +!(k in S.set ? S.set[k] : +a[1]); },
    upd: () => { ui.upd = 1; later(1400, () => { ui.upd = 2; render(); }); }
  };
  function tunnelFor(s){
    if (!s || s.addr) return;
    s.addr = (s.name.normalize('NFD').replace(/[^\w ]/g, '').trim().toLowerCase().replace(/ +/g, '-') || 'server') + '-' + pick(['oak', 'creeper', 'nether', 'castle']) + '.gl.joinmc.link';
    S.tunnels.push({ id: nextId++, name: s.name, addr: s.addr, port: s.port });
  }

  function onClick(e){
    const b = e.target.closest('[data-a]'); if (!b || b.disabled) return;
    const v = b.dataset.a, i = v.indexOf(':'), name = i < 0 ? v : v.slice(0, i);
    if (!ACT[name](i < 0 ? '' : v.slice(i + 1))) render();
  }
  // The boxes that write straight to the state, by name: a key taken from the page could write anywhere in it.
  function typed(k, v){
    if (k === 'cmd') ui.cmd = v; else if (k === 'find') ui.find = v; else if (k === 'tname') ui.tname = v;
    else if (k === 'sort') ui.sort = v; else if (k === 'lver') ui.lver = v; else if (k === 'lsnap') ui.lsnap = v;
  }
  function onInput(e){
    const k = e.target.dataset.k; if (!k || e.isComposing) return; // an accent half typed: compositionend comes back here
    const v = e.target.type === 'checkbox' ? +e.target.checked : e.target.value, d = k.indexOf('.');
    if (k === 'lang') { const url = D.langUrls[v]; if (url && v !== D.lang) location.href = url; return; }
    if (/^hex/.test(k)) { if (/^#[0-9a-f]{6}$/i.test(v)) { S.colors[k.slice(4)] = v; paint(); const c = root.querySelector('[data-k="col.' + k.slice(4) + '"]'); if (c) c.value = v; } return; }
    if (d < 0) typed(k, v); else { const g = k.slice(0, d), f = k.slice(d + 1); ({ q: ui.q, nw: ui.nw, c: ui.draft, col: S.colors, set: S.set })[g][f] = v; }
    if (d > 0 && k.slice(0, d) === 'col') { paint(); const h = root.querySelector('[data-k="hex.' + k.slice(4) + '"]'); if (h) h.value = v.toUpperCase(); return; } // drawing again would shut the colour picker
    if (k === 'cmd') { ui.noSuggest = 0; root.querySelector('.sug').innerHTML = suggestBox(); root.querySelector('.send').disabled = !v.trim(); }
    else if (k === 'tname' || k === 'nw.name' || k === 'nw.seed' || k === 'nw.port' || k === 'nw.rmin' || k === 'nw.rmax' || k === 'q.white') return;
    else render();
  }
  function onKey(e){
    if (e.target.dataset.k !== 'cmd') return;
    const s = suggestions();
    if (e.key === 'Tab' && !e.shiftKey && s.length) { e.preventDefault(); ACT.fill(s[0].word); }
    else if (e.key === 'Escape' && s.length) { e.stopPropagation(); ui.noSuggest = 1; root.querySelector('.sug').innerHTML = ''; }
    else if (e.key === 'ArrowUp' && ui.hist.length) { e.preventDefault(); ui.at = Math.min((ui.at === undefined ? -1 : ui.at) + 1, ui.hist.length - 1); ui.cmd = e.target.value = ui.hist[ui.at]; ui.noSuggest = 1; }
  }
  function onSubmit(e){
    e.preventDefault(); const f = e.target.dataset.f, s = cur();
    if (f === 'cmd') { const c = ui.cmd; ui.cmd = ''; ui.at = undefined; command(s, c); const b = root.querySelector('.log'); render(); if (b) root.querySelector('.log').scrollTop = 1e6; return; }
    if (f === 'white') { const n = (ui.q.white || '').trim(); if (n && !s.white.includes(n)) s.white.push(n); if (n) s.whiteOn = true; ui.q.white = ''; }
    if (f === 'tren') { const x = S.tunnels.find(y => y.id === ui.tren); if (ui.tname.trim()) x.name = ui.tname.trim(); ui.tren = 0; }
    render();
  }

  // One tick a second, and only while the window is on screen: the meters move and somebody talks now and then.
  let seen = false, beat = 0;
  function tick(){
    if (!seen || document.hidden) return;
    beat++;
    S.servers.forEach(s => {
      if (s.state === 'off') return;
      const want = s.state === 'on' ? 5 + s.players.length * 3 : 34;
      s.cpu = Math.max(2, s.cpu + (want - s.cpu) * 0.3 + (Math.random() - 0.5) * 3); s.ram = Math.max(0.1, s.ram + (s.state === 'on' ? (Math.random() - 0.48) * 0.04 : 0.25)); s.up++;
      s.cpuH.push(s.cpu); s.cpuH.shift(); s.ramH.push(s.ram); s.ramH.shift();
    });
    const s = cur();
    if (s && ui.sec === 'servers' && !ui.view) root.querySelectorAll('[data-live]').forEach(e => { e.innerHTML = { cpu: cpuBox, ram: ramBox, up: upBox, tps: tpsBox }[e.dataset.live](s); });
    // Once, on the server with mods: a friend who does not have them, for the notice and the invitation to be seen.
    if (s && s.bed && s.state === 'on' && !s.told && ui.sec === 'servers' && !ui.view && !ui.inv && ++s.wait > 5) { s.told = 1; refuse(s, 'Leo', 'mods', 'This server requires Fabric Loader and Fabric API installed on your client!'); }
    if (beat % 14 === 0 && s && s.state === 'on' && s.players.length) log(s, '<' + pick(s.players) + '> ' + o('talk' + (1 + Math.floor(Math.random() * 6))), 'chat');
  }

  // ------------------------------------------------------------------ the window around it
  function mount(shell){
    win = shell; root = win.querySelector('.dm');
    win.classList.add('ready'); // before drawing: a hidden console cannot be scrolled to its end
    fresh(); render();
    root.addEventListener('input', e => { if ('cmp' in e.target.dataset) e.target.parentElement.style.setProperty('--p', e.target.value + '%'); });
    root.addEventListener('click', onClick); root.addEventListener('input', onInput); root.addEventListener('compositionend', onInput); root.addEventListener('keydown', onKey); root.addEventListener('submit', onSubmit);
    // Its lists only take the mouse wheel once the person is using it: passing over it must not stop the page.
    const live = on => root.classList.toggle('live', on || win.classList.contains('full'));
    win.addEventListener('pointerdown', () => live(true)); root.addEventListener('focusin', () => live(true));
    win.addEventListener('pointerleave', () => live(false));
    // The app is laid out at the size of a real window (BASE_W wide) and shrunk to the room there is, so
    // everything keeps its proportions. Full screen it is shown as it is; on a phone it is laid out for it.
    const scale = () => { const on = win.classList.contains('full'), w = win.clientWidth, k = on && w < 760 ? 1 : on ? Math.min(1, w / BASE_W) : w / BASE_W; win.style.setProperty('--k', k); root.style.width = w / k + 'px'; root.style.height = (win.clientHeight - win.querySelector('.wbar').offsetHeight) / k + 'px'; };
    const bar = win.querySelector('.wbar'), full = on => {
      win.classList.toggle('full', on); document.documentElement.classList.toggle('demo-open', on); live(on); scale();
      bar.querySelector('[data-w=max]').setAttribute('aria-pressed', on);
      if (on) root.focus({ preventScroll: true }); lastView = ''; render();
    };
    win.addEventListener('click', e => {
      const b = e.target.closest('[data-w]'); if (!b) return;
      const w = b.dataset.w;
      if (w === 'max') full(!win.classList.contains('full'));
      else if (w === 'try') full(true);
    });
    document.addEventListener('keydown', e => { if (e.key === 'Escape' && win.classList.contains('full')) full(false); });
    new IntersectionObserver(l => { seen = l[0].isIntersecting; }).observe(win);
    // A console nobody has touched stays at its end when the window changes size.
    scale(); new ResizeObserver(scale).observe(win);
    new ResizeObserver(() => { const l = root.querySelector('.log'); if (l && !root.classList.contains('live')) l.scrollTop = l.scrollHeight; }).observe(root);
    setInterval(tick, 1000);
    // Links of the page that open a screen of the app: <a href="#demo" data-demo="backups">.
    document.addEventListener('click', e => {
      const a = e.target.closest('[data-demo]'); if (!a) return;
      e.preventDefault(); open(a.dataset.demo);
      if (win.offsetWidth < 640) full(true); else win.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' });
    });
  }
  function open(where){
    const own = S.servers.find(s => family(s)) || S.servers[0], keep = cur() || own;
    if (where === 'new') ACT.new();
    else if (/^(tunnels|news|settings|about)$/.test(where)) go({ sec: where });
    else if (/^cfg-/.test(where)) { go({ sec: 'servers', sel: keep.id }); ACT.cfg(where.slice(4)); }
    else go({ sec: 'servers', sel: (where === 'mods' && !family(keep) ? own : keep).id, tab: where });
    if (where === 'new') ui.sec = 'servers';
    render();
  }

  const shell = document.getElementById('demo');
  if (shell) mount(shell);
})();
