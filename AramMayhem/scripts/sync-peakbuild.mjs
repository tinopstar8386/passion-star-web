import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const ROOT_DIR = path.resolve(__dirname, '..');
const OUT_FILE = path.join(ROOT_DIR, 'data', 'peakbuild-data.js');
const OUT_JSON_FILE = path.join(ROOT_DIR, 'data', 'peakbuild-data.json');

const CACHE_DIR = 'C:\\Users\\AD\\.gemini\\antigravity\\brain\\d96906a4-d128-4252-9c9b-2bb635b43c9d\\scratch\\cdragon_cache';
const MERGED_AUGS_FILE = 'C:\\Users\\AD\\.gemini\\antigravity\\brain\\d96906a4-d128-4252-9c9b-2bb635b43c9d\\scratch\\merged_augments.json';

const PB_HEADERS = {
  'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36',
  'Accept': 'application/json,text/html,*/*',
  'Referer': 'https://peakbuild.org/aram-mayhem/vi',
};

function fixMojibake(str) {
  const s = String(str ?? '');
  if (!s) return '';
  if (/Ã[\x80-\xBF]|Ä[\x80-\xBF]|Æ[\x80-\xBF]|áº|á»/.test(s)) {
    try {
      const fixed = Buffer.from(s, 'latin1').toString('utf8');
      if (!fixed.includes('\uFFFD')) return fixed;
    } catch {}
  }
  return s;
}

function readCachedText(filePath) {
  const raw = fs.readFileSync(filePath, 'utf8');
  return raw.includes('Ä á»') || raw.includes('VÃ´') || raw.includes('Ã ')
    ? Buffer.from(raw, 'latin1').toString('utf8')
    : raw;
}

async function fetchTextWithTimeout(url, timeoutMs = 12000) {
  const ac = new AbortController();
  const timer = setTimeout(() => ac.abort(), timeoutMs);
  try {
    const res = await fetch(url, { headers: PB_HEADERS, signal: ac.signal });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    return await res.text();
  } finally {
    clearTimeout(timer);
  }
}

function getRscLinesFromHtml(html) {
  const pushes = [...html.matchAll(/self\.__next_f\.push\(\[1,"([\s\S]*?)"\]\)/g)];
  let out = '';
  for (const m of pushes) {
    try {
      out += JSON.parse('"' + m[1] + '"') + '\n';
    } catch {}
  }
  return out.split('\n');
}

function getRscMapFromHtml(html) {
  const map = {};
  for (const line of getRscLinesFromHtml(html)) {
    const idx = line.indexOf(':');
    if (idx > 0 && idx < 10) {
      try {
        map[line.slice(0, idx)] = JSON.parse(line.slice(idx + 1));
      } catch {}
    }
  }
  return map;
}

function normKey(s) {
  return String(s || '')
    .toLowerCase()
    .replace(/đ/g, 'd')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]/g, '');
}

function normalizeRarity(r) {
  const low = String(r || '').toLowerCase();
  if (low.includes('prism') || low.includes('kim')) return 'prismatic';
  if (low.includes('gold') || low.includes('vang')) return 'gold';
  return 'silver';
}

const BUILD_TYPES = {
  lethality:    { labelVi: 'Sát Lực / Dồn Dame',   color: '#f43f5e' },
  apPoke:       { labelVi: 'Phép Cấu Rỉa',         color: '#38bdf8' },
  spellAd:      { labelVi: 'Đấu Sĩ Kỹ Năng AD',   color: '#fb923c' },
  crit:         { labelVi: 'Xạ Thủ Chí Mạng',      color: '#facc15' },
  tank:         { labelVi: 'Chống Chịu / Tank',    color: '#94a3b8' },
  critAssassin: { labelVi: 'Sát Thủ Chí Mạng',     color: '#e11d48' },
  apAssassin:   { labelVi: 'Sát Thủ Phép',         color: '#a855f7' },
  hpBruiser:    { labelVi: 'Đấu Sĩ Máu / Khổng Lồ', color: '#22c55e' },
  onhit:        { labelVi: 'Tốc Đánh / Đòn Đánh',  color: '#fbbf24' },
  enchanter:    { labelVi: 'Hỗ Trợ / Buff Khiên',  color: '#34d399' },
  apHealth:     { labelVi: 'Pháp Sư Trâu Máu',     color: '#60a5fa' },
  apOnhit:      { labelVi: 'Phép + Tốc Đánh',      color: '#c084fc' },
  apTank:       { labelVi: 'Phép Đỡ Đòn',          color: '#2dd4bf' },
  bruiser:      { labelVi: 'Đấu Sĩ Toàn Diện',     color: '#f97316' },
  critBruiser:  { labelVi: 'Đấu Sĩ Chí Mạng',     color: '#eab308' },
};

const TIER_RANK = { 'S+': 0, S: 1, A: 2, B: 3, C: 4, D: 5 };

async function loadPeakBuildHtml(liveUrl, fallbackFile) {
  try {
    const html = await fetchTextWithTimeout(liveUrl, 12000);
    if (html && html.includes('__next_f')) return html;
  } catch (err) {
    console.warn(`[Fallback cache] ${liveUrl}: ${err.message}`);
  }
  return readCachedText(fallbackFile);
}

async function main() {
  console.log('=== Syncing Aram Mayhem PeakBuild Dataset ===');

  // 1. Load Riot DataDragon Champions & Items (16.23.1)
  const ddChampsRaw = JSON.parse(readCachedText(path.join(CACHE_DIR, 'dd_16_23_1_champions_vi.json')));
  const ddItemsRaw = JSON.parse(readCachedText(path.join(CACHE_DIR, 'dd_16_23_1_items_vi.json')));
  const ddVersion = ddChampsRaw.version || '16.23.1';
  const ddChamps = ddChampsRaw.data;
  const ddItems = ddItemsRaw.data;

  // 2. Load PeakBuild Live Champion & Augment Tier Lists (fallback to cache)
  const [pbChampsHtml, pbAugViHtml, pbAugEnHtml] = await Promise.all([
    loadPeakBuildHtml('https://peakbuild.org/aram-mayhem/vi/champions', path.join(CACHE_DIR, 'pb_vi_champions.html')),
    loadPeakBuildHtml('https://peakbuild.org/aram-mayhem/vi/augments', path.join(CACHE_DIR, 'pb_vi_augments.html')),
    loadPeakBuildHtml('https://peakbuild.org/aram-mayhem/en/augments', path.join(CACHE_DIR, 'pb_en_augments.html')),
  ]);

  const pbChampTiers = {};
  const pbChampMap = getRscMapFromHtml(pbChampsHtml);
  for (const val of Object.values(pbChampMap)) {
    const str = JSON.stringify(val);
    if (!str.includes('/static/champions/') || !str.includes('Tỉ lệ chọn')) continue;
    const idMatch = str.match(/\/static\/champions\/([^."]+)\.png/);
    const tierMatch = str.match(/inline-grid[^"]*bg-tier-[^"]*","data-tier":"\$undefined","aria-hidden":"\$undefined","children":"([^"]+)"/);
    const pickMatch = str.match(/Tỉ lệ chọn ([0-9.]+)%/);
    if (idMatch && tierMatch && !pbChampTiers[idMatch[1]]) {
      pbChampTiers[idMatch[1]] = {
        tier: tierMatch[1],
        pickRate: pickMatch ? parseFloat(pickMatch[1]) : 0,
      };
    }
  }

  const augViLine = getRscLinesFromHtml(pbAugViHtml).find((l) => l.includes('"/aram-mayhem/vi/augments/'));
  const pbAugViList = augViLine ? JSON.parse(augViLine.slice(augViLine.indexOf(':') + 1))[3].children[2][3].items : [];
  const augEnLine = getRscLinesFromHtml(pbAugEnHtml).find((l) => l.includes('"/aram-mayhem/en/augments/'));
  const pbAugEnList = augEnLine ? JSON.parse(augEnLine.slice(augEnLine.indexOf(':') + 1))[3].children[2][3].items : [];
  const pbAugEnById = new Map(pbAugEnList.map((x) => [Number(x.id), x]));

  // 3. CommunityDragon Cherry + merged_augments (for Vietnamese descriptions)
  const viCherry = JSON.parse(fs.readFileSync(path.join(CACHE_DIR, 'vi_cherry.json'), 'utf8'));
  const enCherry = JSON.parse(fs.readFileSync(path.join(CACHE_DIR, 'en_cherry.json'), 'utf8'));
  const viCherryById = new Map(viCherry.map((x) => [Number(x.id), x]));
  const enCherryById = new Map(enCherry.map((x) => [Number(x.id), x]));

  const mergedAugs = JSON.parse(fs.readFileSync(MERGED_AUGS_FILE, 'utf8'));
  const mergedByApi = new Map();
  const mergedByName = new Map();
  for (const ma of mergedAugs) {
    if (ma.apiName) mergedByApi.set(normKey(ma.apiName), ma);
    if (ma.id) mergedByName.set(normKey(ma.id), ma);
    if (ma.nameVi) mergedByName.set(normKey(ma.nameVi), ma);
    if (ma.nameEn) mergedByName.set(normKey(ma.nameEn), ma);
    for (const al of (ma.aliasesVi || [])) {
      mergedByName.set(normKey(al), ma);
    }
  }

  // 4. Load Live 26.23 & Cached 26.22 PeakBuild Playbooks
  let plans23 = [];
  let activePatch = '26.23';
  try {
    const raw23 = await fetchTextWithTimeout('https://peakbuild.org/api/playbook?patch=26.23&locale=vi', 15000);
    const parsed23 = JSON.parse(fixMojibake(raw23));
    if (Array.isArray(parsed23?.plans) && parsed23.plans.length > 0) {
      plans23 = parsed23.plans;
    }
  } catch (err) {
    console.warn(`[Warning] PeakBuild 26.23 fetch failed (${err.message}), using 26.22 only.`);
    activePatch = '26.22';
  }

  let plans22 = [];
  try {
    const parsed22 = JSON.parse(readCachedText(path.join(CACHE_DIR, 'pb_api_playbook_vi.json')));
    if (Array.isArray(parsed22?.plans)) plans22 = parsed22.plans;
  } catch (err) {
    console.warn('[Warning] Failed loading cached 26.22 playbook:', err.message);
  }

  console.log(`Loaded plans -> 26.23: ${plans23.length}, 26.22: ${plans22.length}`);

  // 5. Build Canonical Augments Dictionary (100% coverage of every pbId in PeakBuild plans & tier list)
  const augByPbId = new Map();
  function upsertAugment(pbIdRaw, seed = {}) {
    const pbId = Number(pbIdRaw);
    if (!pbId || Number.isNaN(pbId)) return;
    const prev = augByPbId.get(pbId) || {};
    const cVi = viCherryById.get(pbId);
    const cEn = enCherryById.get(pbId);
    const pbEn = pbAugEnById.get(pbId);

    const apiKey = cVi?.augmentNameId || '';
    const candidateNames = [
      seed.nameVi,
      cVi?.nameTRA,
      seed.nameEn,
      pbEn?.name,
      cEn?.nameTRA,
      seed.slug,
      apiKey,
      apiKey.replace(/^ARAM_/, ''),
    ].filter(Boolean);

    let matched = apiKey ? mergedByApi.get(normKey(apiKey)) : null;
    if (!matched) {
      for (const nm of candidateNames) {
        matched = mergedByName.get(normKey(nm));
        if (matched) break;
      }
    }

    const nameVi = fixMojibake(seed.nameVi || prev.nameVi || matched?.nameVi || cVi?.nameTRA || `Lõi #${pbId}`);
    const nameEn = fixMojibake(seed.nameEn || prev.nameEn || pbEn?.name || cEn?.nameTRA || matched?.nameEn || seed.slug || '');
    const slug = String(seed.slug || prev.slug || normKey(nameEn || nameVi));
    const rarity = normalizeRarity(seed.rarity || prev.rarity || cVi?.rarity || matched?.tier);
    const tier = String(seed.tier || prev.tier || matched?.metaRank || 'B');
    const descVi = fixMojibake(seed.descVi || prev.descVi || matched?.descVi || cVi?.summaryDescription || '').trim();
    const iconUrl = `https://peakbuild.org/static/augments/${pbId}.png`;
    const inKiwi = Boolean(seed.inKiwi ?? prev.inKiwi ?? matched?.inKiwi ?? true);

    augByPbId.set(pbId, { pbId, id: matched?.id || slug, slug, nameVi, nameEn, rarity, tier, descVi, iconUrl, inKiwi });
  }

  for (const it of pbAugViList) {
    upsertAugment(it.id, {
      nameVi: it.name,
      slug: String(it.href || '').split('/').pop(),
      rarity: it.rarity,
      tier: it.entry?.tier || 'B',
      inKiwi: it.group === 'live',
    });
  }

  // Merge all augments referenced in plans (26.23 & 26.22)
  for (const entry of [...plans23, ...plans22]) {
    const p = entry.plan;
    for (const a of [...(p.core || []), ...(p.flex || [])]) {
      upsertAugment(a.id, {
        nameVi: a.name?.vi,
        slug: a.slug,
        rarity: a.rarity,
      });
    }
  }

  // Also ensure any live KIWI / merged augment with matching cherry ID is included even if rare
  for (const c of viCherry) {
    const matched = mergedByApi.get(normKey(c.augmentNameId)) || mergedByName.get(normKey(c.nameTRA));
    if (matched && matched.inKiwi && !augByPbId.has(Number(c.id))) {
      upsertAugment(c.id, {
        nameVi: matched.nameVi,
        nameEn: matched.nameEn,
        rarity: matched.tier,
        tier: matched.metaRank || 'C',
        descVi: matched.descVi,
        inKiwi: true,
      });
    }
  }

  const augments = [...augByPbId.values()].sort((a, b) => {
    const ta = TIER_RANK[a.tier] ?? 9;
    const tb = TIER_RANK[b.tier] ?? 9;
    if (ta !== tb) return ta - tb;
    return a.nameVi.localeCompare(b.nameVi, 'vi');
  });

  // 6. Build Champions List (all 173)
  const champions = Object.values(ddChamps)
    .map((c) => {
      const pbInfo = pbChampTiers[c.id] || {};
      return {
        id: c.id,
        nameVi: fixMojibake(c.name),
        titleVi: fixMojibake(c.title),
        numKey: Number(c.key),
        tier: pbInfo.tier || 'B',
        pickRate: pbInfo.pickRate || 0,
        roles: c.tags || [],
      };
    })
    .sort((a, b) => {
      const ta = TIER_RANK[a.tier] ?? 9;
      const tb = TIER_RANK[b.tier] ?? 9;
      if (ta !== tb) return ta - tb;
      return a.nameVi.localeCompare(b.nameVi, 'vi');
    });

  const ddIdSet = new Set(champions.map((c) => c.id));

  // 7. Build Items Dictionary (all boots + DataDragon + 100% plan items)
  const items = {};
  const STANDARD_BOOT_IDS = ['3006', '3020', '3047', '3111', '3158', '3009'];
  for (const id of Object.keys(ddItems)) {
    const it = ddItems[id];
    const inAram = !it.maps || it.maps['12'] !== false;
    if (inAram || STANDARD_BOOT_IDS.includes(id)) {
      items[id] = {
        nameVi: fixMojibake(it.name),
        gold: Number(it.gold?.total || 0),
      };
    }
  }

  // 8. Merge Playbooks (26.23 first -> non-duplicate 26.22 fallback)
  const plansByChamp = {};
  const seenPlanKeys = new Set();

  function addPlans(rawPlans, patchNum) {
    for (const entry of rawPlans) {
      const p = entry?.plan;
      if (!p || !p.champion?.id) continue;
      let champId = p.champion.id;
      if (!ddIdSet.has(champId)) {
        const match = champions.find((c) => c.id.toLowerCase() === champId.toLowerCase());
        if (!match) continue;
        champId = match.id;
      }

      const coreIds = (p.core || []).map((a) => Number(a.id)).filter(Boolean);
      const flexIds = (p.flex || []).map((a) => Number(a.id)).filter(Boolean);
      const itemIds = [];
      for (const it of (p.items || [])) {
        const sid = String(it.id);
        itemIds.push(sid);
        if (!items[sid]) {
          items[sid] = {
            nameVi: fixMojibake(it.name?.vi || ddItems[sid]?.name || `#${sid}`),
            gold: Number(ddItems[sid]?.gold?.total || 3000),
          };
        } else if (it.name?.vi && (!items[sid].nameVi || items[sid].nameVi.startsWith('#'))) {
          items[sid].nameVi = fixMojibake(it.name.vi);
        }
      }

      const dedupKey = `${champId}|${p.buildType}|${[...coreIds].sort((a, b) => a - b).join(',')}`;
      if (seenPlanKeys.has(dedupKey)) continue;
      seenPlanKeys.add(dedupKey);

      if (!plansByChamp[champId]) plansByChamp[champId] = [];
      plansByChamp[champId].push([
        Number(p.rank || 99),
        String(p.tier || 'B'),
        String(p.buildType || 'bruiser'),
        Number(p.games || 0),
        Array.isArray(p.typical) ? p.typical.map(Number) : [0, 0, 0],
        Array.isArray(p.peak) ? p.peak.map(Number) : [0, 0, 0],
        p.lifts && typeof p.lifts === 'object' ? p.lifts : {},
        coreIds,
        flexIds,
        itemIds,
        patchNum,
      ]);
    }
  }

  addPlans(plans23, 23);
  addPlans(plans22, 22);

  // Verify coverage
  let totalPlans = 0;
  const missingPbIds = new Set();
  const augSet = new Set(augments.map((a) => a.pbId));
  for (const cid of Object.keys(plansByChamp)) {
    plansByChamp[cid].sort((a, b) => {
      if (a[10] !== b[10]) return b[10] - a[10]; // 26.23 before 26.22
      const ta = TIER_RANK[a[1]] ?? 9;
      const tb = TIER_RANK[b[1]] ?? 9;
      if (ta !== tb) return ta - tb;
      return a[0] - b[0];
    });
    totalPlans += plansByChamp[cid].length;
    for (const pl of plansByChamp[cid]) {
      for (const id of [...pl[7], ...pl[8]]) {
        if (!augSet.has(id)) missingPbIds.add(id);
      }
    }
  }

  const payload = {
    meta: {
      ddVersion,
      peakbuildPatch: activePatch,
      syncedAt: new Date().toISOString(),
      championsCount: champions.length,
      augmentsCount: augments.length,
      plansCount: totalPlans,
    },
    buildTypes: BUILD_TYPES,
    champions,
    augments,
    items,
    plansByChamp,
  };

  fs.mkdirSync(path.dirname(OUT_FILE), { recursive: true });
  const jsonPayload = JSON.stringify(payload);
  const jsOut = `// Auto-generated by AramMayhem/scripts/sync-peakbuild.mjs\nwindow.PEAKBUILD_DATA = ${jsonPayload};\n`;
  fs.writeFileSync(OUT_FILE, jsOut, 'utf8');
  fs.writeFileSync(OUT_JSON_FILE, jsonPayload, 'utf8');

  console.log('Generated:', OUT_FILE, 'and', OUT_JSON_FILE);
  console.log('Stats:', {
    ddVersion,
    peakbuildPatch: activePatch,
    champions: champions.length,
    augments: augments.length,
    items: Object.keys(items).length,
    plansCount: totalPlans,
    champsWithPlans: Object.keys(plansByChamp).length,
    missingPbIds: [...missingPbIds],
  });

  if (missingPbIds.size > 0) {
    throw new Error(`Missing augment metadata for pbIds: ${[...missingPbIds].join(', ')}`);
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
