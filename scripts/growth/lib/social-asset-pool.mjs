/**
 * Zero-spend daily social media asset pool & sourcing engine.
 *
 * Sourcing order (strict):
 *   1. owned               — Approved candid photos owned by GetTrainMate
 *   2. verified_free_stock — Approved free candid action shots with verified commercial-use rights
 *   3. approved_fallback   — Approved GetTrainMate app screenshot or branded graphic
 *   4. skip                — If none are available unused, skip and return a clear reason
 *
 * Enforces category visual standards (TRAIN = 2 adults training together,
 * VIBE = small group >= 3 in a visible activity, DATE = 2 adults in a clear active outing),
 * blocks previously published photos AND alternate crops of the same source photo,
 * and builds captions AFTER image selection so copy matches what viewers actually see.
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { assessPhotoQuality } from './social-image-bedrock.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.join(__dirname, '../../..');
export const ASSET_POOL_PATH = path.join(REPO_ROOT, 'docs/growth/owned-social/asset-pool.json');

export const SOURCING_ORDER = ['owned', 'verified_free_stock', 'approved_fallback'];

const VALID_CROP_POSITIONS = new Set(['attention', 'center', 'north', 'south', 'east', 'west', 'entropy']);

function hashSeed(input) {
  let h = 2166136261;
  const str = String(input || '');
  for (let i = 0; i < str.length; i++) {
    h ^= str.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return Math.abs(h) >>> 0;
}

export function loadAssetPool(poolPath = ASSET_POOL_PATH) {
  if (!fs.existsSync(poolPath)) {
    return { version: 'missing', owned: [], verified_free_stock: [], approved_fallback: [] };
  }
  const raw = JSON.parse(fs.readFileSync(poolPath, 'utf8'));
  return {
    version: raw.version || 'unknown',
    sourcingOrder: Array.isArray(raw.sourcingOrder) ? raw.sourcingOrder : SOURCING_ORDER,
    owned: Array.isArray(raw.owned) ? raw.owned : [],
    verified_free_stock: Array.isArray(raw.verified_free_stock) ? raw.verified_free_stock : [],
    approved_fallback: Array.isArray(raw.approved_fallback) ? raw.approved_fallback : []
  };
}

export function canonicalSourcePhotoKey(asset) {
  if (!asset) return '';
  if (asset.sourcePhotoKey) return String(asset.sourcePhotoKey).trim().toLowerCase();
  if (asset.unsplashId) return `unsplash:${String(asset.unsplashId).trim().toLowerCase()}`;
  if (asset.localPath) return `local:${String(asset.localPath).replace(/\\/g, '/').trim().toLowerCase()}`;
  if (asset.sourceUrl) return `url:${String(asset.sourceUrl).trim().toLowerCase()}`;
  return '';
}

export function computeCropSignature(asset) {
  if (!asset) return '';
  const id = String(asset.assetId || '').trim();
  const pos = String(asset.cropPosition || 'center').trim().toLowerCase();
  const framing = String(asset.framing || 'default').trim().toLowerCase();
  return `${id}:${pos}:${framing}`;
}

export function collectPublishedAssetKeys(entries = []) {
  const usedAssetIds = new Set();
  const usedLegacyIds = new Set();
  const usedSourcePhotoKeys = new Set();
  const usedCropSignatures = new Set();
  const recentSports = [];
  const recentSettings = [];
  const recentFramings = [];

  const published = (entries || []).filter(
    (e) => e && (e.status === 'published' || Boolean(e.facebookPostId) || Boolean(e.instagramPostId))
  );

  for (const e of published) {
    if (e.assetId) usedAssetIds.add(String(e.assetId).trim());
    if (e.stockPhotoId) usedLegacyIds.add(String(e.stockPhotoId).trim());
    if (e.unsplashId) {
      const uid = String(e.unsplashId).trim().toLowerCase();
      usedLegacyIds.add(uid);
      usedSourcePhotoKeys.add(`unsplash:${uid}`);
    }
    if (e.sourcePhotoKey) usedSourcePhotoKeys.add(String(e.sourcePhotoKey).trim().toLowerCase());
    if (e.assetSourceUrl) {
      const m = String(e.assetSourceUrl).match(/(photo-[a-z0-9-]+)/i);
      if (m) usedSourcePhotoKeys.add(`unsplash:${m[1].toLowerCase()}`);
    }
    if (e.cropSignature) usedCropSignatures.add(String(e.cropSignature).trim());
  }

  for (const e of published.slice().reverse().slice(0, 6)) {
    const sp = String(e.sport || e.semanticActivity || '').toLowerCase().trim();
    if (sp) recentSports.push(sp);
    const set = String(e.setting || '').toLowerCase().trim();
    if (set) recentSettings.push(set);
    const fr = String(e.framing || '').toLowerCase().trim();
    if (fr) recentFramings.push(fr);
  }

  return {
    usedAssetIds,
    usedLegacyIds,
    usedSourcePhotoKeys,
    usedCropSignatures,
    recentSports: new Set(recentSports),
    recentSettings: new Set(recentSettings),
    recentFramings: new Set(recentFramings)
  };
}

export function isAssetAlreadyPublished(asset, usedKeys) {
  if (!asset || !usedKeys) return false;
  const id = String(asset.assetId || '').trim();
  if (id && (usedKeys.usedAssetIds.has(id) || usedKeys.usedLegacyIds.has(id))) return true;
  if (asset.unsplashId && usedKeys.usedLegacyIds.has(String(asset.unsplashId).trim().toLowerCase())) return true;
  const photoKey = canonicalSourcePhotoKey(asset);
  if (photoKey && usedKeys.usedSourcePhotoKeys.has(photoKey)) return true;
  for (const leg of asset.legacyStockIds || []) {
    if (usedKeys.usedLegacyIds.has(String(leg).trim())) return true;
  }
  const sig = computeCropSignature(asset);
  if (sig && usedKeys.usedCropSignatures.has(sig)) return true;
  return false;
}

/**
 * Enforce category visual requirements in the final 4:5 crop:
 * - TRAIN: 2 adults visibly training together (spot, drill, coaching). No solo athletes.
 * - VIBE:  small group (>= 3) visibly interacting in a social activity. No generic crowds/poses.
 * - DATE:  2 casually dressed adults in a clear active outing with both faces clear.
 */
export function assessAssetCategoryFit(asset, mode) {
  const m = String(mode || '').toUpperCase();
  if (!asset || typeof asset !== 'object') return { ok: false, reason: 'invalid_asset' };
  if (asset.sourceTier === 'approved_fallback') {
    return asset.approved === true ? { ok: true } : { ok: false, reason: 'fallback_not_approved' };
  }

  if (asset.visuallyVerifiedCrop !== true) {
    return { ok: false, reason: 'crop_not_visually_verified' };
  }
  if (asset.activityVisible !== true) {
    return { ok: false, reason: 'activity_not_visible' };
  }
  if (asset.facesClear !== true) {
    return { ok: false, reason: 'faces_not_clear_in_crop' };
  }

  const count = Number(asset.subjectCount || 0);
  const scene = String(asset.scene || '').toLowerCase();

  if (/wedding|bride|groom|isolated hands|headless|silhouette|solo\b/i.test(scene)) {
    return { ok: false, reason: 'prohibited_scene_pattern' };
  }

  if (m === 'TRAIN') {
    if (count < 2) return { ok: false, reason: 'train_requires_two_adults_training_together' };
  } else if (m === 'VIBE') {
    if (count < 3) return { ok: false, reason: 'vibe_requires_small_group_activity' };
  } else if (m === 'DATE') {
    if (count !== 2) return { ok: false, reason: 'date_requires_two_adults_active_outing' };
  }

  return { ok: true };
}

export function validateAssetRecord(asset) {
  const issues = [];
  if (!asset || typeof asset !== 'object') return ['invalid_asset_object'];
  if (!asset.assetId) issues.push('missing_assetId');
  if (!asset.sourceTier || !SOURCING_ORDER.includes(asset.sourceTier)) issues.push('invalid_sourceTier');
  if (asset.approved !== true) issues.push('not_approved');
  if (!asset.license) issues.push('missing_license');
  if (!asset.sourceUrl && !asset.localPath) issues.push('missing_source');
  if (!Array.isArray(asset.modes) || !asset.modes.length) issues.push('missing_modes');
  if (asset.sourceTier === 'verified_free_stock') {
    if (!/commercial/i.test(String(asset.license || ''))) issues.push('unverified_commercial_rights');
    if (!asset.imageUrl && !asset.unsplashId) issues.push('missing_stock_url');
  }
  if (asset.sourceTier === 'owned' || asset.sourceTier === 'approved_fallback') {
    if (!asset.localPath) issues.push('missing_localPath');
  }
  if (asset.cropPosition && !VALID_CROP_POSITIONS.has(String(asset.cropPosition).toLowerCase())) {
    issues.push(`invalid_cropPosition:${asset.cropPosition}`);
  }
  if (asset.sourceTier !== 'approved_fallback') {
    for (const m of asset.modes || []) {
      const fit = assessAssetCategoryFit(asset, m);
      if (!fit.ok) issues.push(`category_fit_${m}:${fit.reason}`);
    }
  }
  return issues;
}

function localAssetExists(asset, repoRoot = REPO_ROOT) {
  if (!asset?.localPath) return false;
  const abs = path.isAbsolute(asset.localPath) ? asset.localPath : path.join(repoRoot, asset.localPath);
  return fs.existsSync(abs);
}

function scoreCandidateVariety(asset, { usedKeys, preferredActivity = '' } = {}) {
  let score = 0;
  const sport = String(asset.sport || '').toLowerCase();
  const setting = String(asset.setting || '').toLowerCase();
  const framing = String(asset.framing || '').toLowerCase();
  const pref = String(preferredActivity || '').toLowerCase();

  if (pref && (sport === pref || String(asset.scene || '').toLowerCase().includes(pref))) {
    score += 4;
  }
  if (sport && !usedKeys.recentSports.has(sport)) score += 6;
  if (setting && !usedKeys.recentSettings.has(setting)) score += 4;
  if (framing && !usedKeys.recentFramings.has(framing)) score += 3;
  return score;
}

/**
 * Select next unused approved asset strictly following:
 *   owned -> verified_free_stock -> approved_fallback -> skip
 */
export function selectSourcedAsset({
  mode = 'TRAIN',
  isoDate = '',
  contentId = '',
  activity = '',
  publishedLogEntries = [],
  recentEntries = [],
  excludeAssetIds = [],
  pool = null,
  repoRoot = REPO_ROOT
} = {}) {
  const m = String(mode || 'TRAIN').toUpperCase();
  const loadedPool = pool || loadAssetPool();
  const combinedHistory = [...(publishedLogEntries || []), ...(recentEntries || [])];
  const usedKeys = collectPublishedAssetKeys(combinedHistory);
  for (const id of excludeAssetIds || []) {
    if (id) usedKeys.usedAssetIds.add(String(id).trim());
  }

  const seed = hashSeed(`${isoDate}:${contentId}:${m}:${activity}`);
  const tierDiagnostics = [];

  for (const tier of SOURCING_ORDER) {
    const rawList = Array.isArray(loadedPool[tier]) ? loadedPool[tier] : [];
    const eligible = rawList.filter((asset) => {
      if (validateAssetRecord(asset).length > 0) return false;
      const modes = (asset.modes || []).map((x) => String(x).toUpperCase());
      if (!modes.includes(m)) return false;
      if (!assessAssetCategoryFit(asset, m).ok) return false;
      if ((tier === 'owned' || tier === 'approved_fallback') && !localAssetExists(asset, repoRoot)) {
        return false;
      }
      if (tier !== 'approved_fallback' && isAssetAlreadyPublished(asset, usedKeys)) {
        return false;
      }
      if (tier === 'approved_fallback' && excludeAssetIds?.includes(asset.assetId)) {
        return false;
      }
      return true;
    });

    if (!eligible.length) {
      tierDiagnostics.push(`${tier}:0_available`);
      continue;
    }

    const ranked = eligible
      .map((asset) => ({
        asset,
        varietyScore: scoreCandidateVariety(asset, { usedKeys, preferredActivity: activity }),
        tieBreaker: hashSeed(`${seed}:${asset.assetId}`)
      }))
      .sort((a, b) => b.varietyScore - a.varietyScore || a.tieBreaker - b.tieBreaker);

    const chosen = ranked[0].asset;
    return {
      ok: true,
      skipped: false,
      asset: {
        ...chosen,
        sourcePhotoKey: canonicalSourcePhotoKey(chosen),
        cropPosition: VALID_CROP_POSITIONS.has(String(chosen.cropPosition || '').toLowerCase())
          ? String(chosen.cropPosition).toLowerCase()
          : 'center',
        cropSignature: computeCropSignature(chosen)
      },
      tierDiagnostics
    };
  }

  return {
    ok: false,
    skipped: true,
    reason: `no_approved_media_available:${m}:${tierDiagnostics.join(',')}`,
    tierDiagnostics
  };
}

export async function resolveSourcedAssetBuffer(
  asset,
  { fetchImpl = globalThis.fetch, sharpImpl = null, timeoutMs = 20000, repoRoot = REPO_ROOT } = {}
) {
  if (!asset) return { ok: false, error: 'missing_asset' };

  if (asset.sourceTier === 'owned' || asset.sourceTier === 'approved_fallback') {
    const abs = path.isAbsolute(asset.localPath) ? asset.localPath : path.join(repoRoot, asset.localPath);
    if (!fs.existsSync(abs)) {
      return { ok: false, error: `local_asset_missing:${abs}` };
    }
    const buffer = fs.readFileSync(abs);
    if (asset.sourceTier === 'owned') {
      const quality = await assessPhotoQuality(buffer, sharpImpl);
      if (!quality.ok) return { ok: false, error: `owned_quality_failed:${quality.reason}` };
    }
    return {
      ok: true,
      buffer,
      sourceUrl: asset.sourceUrl || `repo://${asset.localPath}`,
      localSourcePath: abs
    };
  }

  const url =
    asset.imageUrl ||
    (asset.unsplashId
      ? `https://images.unsplash.com/${asset.unsplashId}?w=1080&h=1350&fit=crop&crop=faces,center&q=85&auto=format`
      : '');
  if (!url) return { ok: false, error: 'missing_stock_image_url' };

  const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
  const timer = controller ? setTimeout(() => controller.abort(), timeoutMs) : null;
  try {
    const res = await fetchImpl(url, controller ? { signal: controller.signal } : {});
    if (!res.ok) return { ok: false, error: `stock_fetch_http_${res.status}` };
    const buffer = Buffer.from(await res.arrayBuffer());
    const quality = await assessPhotoQuality(buffer, sharpImpl);
    if (!quality.ok) return { ok: false, error: `stock_quality_failed:${quality.reason}` };
    return { ok: true, buffer, sourceUrl: url, quality };
  } catch (e) {
    return { ok: false, error: e instanceof Error ? e.message : 'stock_fetch_failed' };
  } finally {
    if (timer) clearTimeout(timer);
  }
}

export function resolveShortPostHeadline(asset, mode = 'TRAIN', fallbackHeadline = '') {
  const m = String(mode || 'TRAIN').toUpperCase();
  const specific = asset?.shortHeadlineByMode?.[m];
  if (specific && String(specific).trim()) return String(specific).trim();
  if (fallbackHeadline && String(fallbackHeadline).trim()) return String(fallbackHeadline).trim();
  if (m === 'VIBE') return 'PLAY TOGETHER.';
  if (m === 'DATE') return 'START ACTIVE.';
  return 'TRAIN TOGETHER.';
}

/**
 * Build caption AFTER selecting the image so the caption describes what viewers
 * actually see, with compliance footer and zero implication that stock subjects
 * are GetTrainMate users or matched couples.
 */
export function buildCaptionForSelectedAsset(asset, { mode = 'TRAIN', language = 'en', fallbackTemplate = '' } = {}) {
  const m = String(mode || 'TRAIN').toUpperCase();
  const lang = String(language || 'en').toLowerCase().slice(0, 2);
  const byMode = asset?.captionByMode?.[m];
  const raw = (byMode && (byMode[lang] || byMode.en)) || fallbackTemplate || '';
  const footer =
    lang === 'es'
      ? 'GetTrainMate. Sin coincidencias garantizadas — tú decides con quién quedar.'
      : lang === 'ru'
        ? 'GetTrainMate. Совпадения не гарантируем — вы сами решаете, с кем общаться.'
        : 'GetTrainMate. No guaranteed matches — you decide who you meet.';
  const body = String(raw).trim();
  if (/GetTrainMate/i.test(body) && /no guaranteed|sin coincidencias|не гарантируем/i.test(body)) {
    return body;
  }
  return `${body}\n\n${footer}`;
}

/**
 * Guard: stock/owned captions must never imply that people pictured in a stock photo
 * are GetTrainMate users or a couple who matched on the app.
 */
const IMPLIED_PICTURED_USERS_PATTERNS = [
  /\b(this|these)\s+(couple|two|pair|friends|runners|players)\s+(met|matched|found each other)\s+on\s+gettrainmate\b/i,
  /\bpictured\s+(here|above)\b/i,
  /\breal\s+gettrainmate\s+(couple|users|members|match)\b/i,
  /\bgettrainmate\s+couple\b/i,
  /\bmeet\s+[A-Z][a-z]+\s+and\s+[A-Z][a-z]+,?\s+who\s+(met|matched)\b/i
];

export function assertCaptionDoesNotImplyPicturedUsers(caption = '') {
  const text = String(caption || '');
  for (const re of IMPLIED_PICTURED_USERS_PATTERNS) {
    if (re.test(text)) {
      return { ok: false, reason: `caption_implies_pictured_users:${re}` };
    }
  }
  return { ok: true };
}
