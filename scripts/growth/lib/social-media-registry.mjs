/**
 * Durable cross-channel (Facebook + Instagram) media fingerprint & source-ID registry.
 *
 * Blocks repeats BEFORE anything enters the publishing queue by checking:
 *   1. Exact source IDs (`assetId`, `sourcePhotoKey`, `stockPhotoId`, `unsplashId`)
 *   2. Exact binary hash (`sha256`)
 *   3. Full-frame 64-bit dHash
 *   4. Upper-center 64-bit dHash + 64-bit aHash (strips bottom text overlays, top branding,
 *      and outer crop margins so resized, recropped, or rebranded copies are still caught!)
 *
 * Tracks statuses: `published`, `queued`, `rejected`.
 * Preserves intentional same-day Facebook + Instagram cross-posting via `creativeId` + `isoDate`,
 * while blocking reuse on any later day.
 */
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.join(__dirname, '../../..');
export const MEDIA_REGISTRY_PATH = path.join(REPO_ROOT, 'docs/growth/owned-social/media-registry.json');

const FULL_DHASH_THRESHOLD = 10;
const CORE_DHASH_THRESHOLD = 11;
const CORE_AHASH_THRESHOLD = 10;

async function getSharp(sharpImpl) {
  if (sharpImpl) return sharpImpl;
  const mod = await import('sharp');
  return mod.default;
}

function bitsToHex(bits) {
  let out = '';
  for (let i = 0; i < bits.length; i += 4) {
    out += parseInt(bits.slice(i, i + 4), 2).toString(16);
  }
  return out;
}

function hexToBits(hex) {
  let out = '';
  for (const ch of String(hex || '')) {
    out += parseInt(ch, 16).toString(2).padStart(4, '0');
  }
  return out;
}

export function hammingHex(hexA, hexB) {
  if (!hexA || !hexB || hexA.length !== hexB.length) return 64;
  const a = hexToBits(hexA);
  const b = hexToBits(hexB);
  let d = 0;
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) d++;
  return d;
}

async function computeDHashHex(sharpInstance) {
  const { data } = await sharpInstance
    .clone()
    .grayscale()
    .resize(9, 8, { fit: 'fill' })
    .raw()
    .toBuffer({ resolveWithObject: true });
  let bits = '';
  for (let y = 0; y < 8; y++) {
    for (let x = 0; x < 8; x++) {
      bits += data[y * 9 + x] < data[y * 9 + x + 1] ? '1' : '0';
    }
  }
  return bitsToHex(bits);
}

async function computeAHashHex(sharpInstance) {
  const { data } = await sharpInstance
    .clone()
    .grayscale()
    .resize(8, 8, { fit: 'fill' })
    .raw()
    .toBuffer({ resolveWithObject: true });
  let sum = 0;
  for (let i = 0; i < data.length; i++) sum += data[i];
  const avg = sum / data.length;
  let bits = '';
  for (let i = 0; i < data.length; i++) bits += data[i] >= avg ? '1' : '0';
  return bitsToHex(bits);
}

/**
 * Compute overlay-resilient & crop-resilient fingerprints for an image buffer.
 */
export async function computeImageFingerprints(imageBuffer, { sharpImpl = null } = {}) {
  const sharp = await getSharp(sharpImpl);
  const buf = Buffer.isBuffer(imageBuffer) ? imageBuffer : Buffer.from(imageBuffer);
  const sha256 = crypto.createHash('sha256').update(buf).digest('hex');

  const base = sharp(buf).rotate();
  const meta = await base.metadata();
  const w = meta.width || 1080;
  const h = meta.height || 1350;

  // Core subject region: strips top 10% (brand header), bottom 28% (headline/CTA overlay),
  // and 10% on left/right (mild recrops).
  const cropLeft = Math.max(0, Math.round(w * 0.1));
  const cropTop = Math.max(0, Math.round(h * 0.1));
  const cropW = Math.max(16, Math.round(w * 0.8));
  const cropH = Math.max(16, Math.round(h * 0.62));
  const core = base.clone().extract({ left: cropLeft, top: cropTop, width: cropW, height: cropH });

  const [dhashFull, dhashCore, ahashCore] = await Promise.all([
    computeDHashHex(base),
    computeDHashHex(core),
    computeAHashHex(core)
  ]);

  return { sha256, dhashFull, dhashCore, ahashCore, width: w, height: h };
}

export function loadMediaRegistry(registryPath = MEDIA_REGISTRY_PATH) {
  if (!fs.existsSync(registryPath)) {
    return { version: '2026-12-10-v1', updatedAtUtc: null, records: [] };
  }
  const parsed = JSON.parse(fs.readFileSync(registryPath, 'utf8'));
  return {
    version: parsed.version || '2026-12-10-v1',
    updatedAtUtc: parsed.updatedAtUtc || null,
    records: Array.isArray(parsed.records) ? parsed.records : []
  };
}

export function saveMediaRegistry(registry, registryPath = MEDIA_REGISTRY_PATH) {
  fs.mkdirSync(path.dirname(registryPath), { recursive: true });
  const next = {
    version: registry.version || '2026-12-10-v1',
    updatedAtUtc: new Date().toISOString(),
    records: registry.records || []
  };
  fs.writeFileSync(registryPath, JSON.stringify(next, null, 2) + '\n', 'utf8');
  return next;
}

function normalizeSourceIds(item) {
  const ids = new Set();
  for (const k of ['assetId', 'sourcePhotoKey', 'stockPhotoId', 'unsplashId']) {
    const v = String(item?.[k] || '').trim().toLowerCase();
    if (v) ids.add(v);
  }
  if (Array.isArray(item?.sourceIds)) {
    for (const v of item.sourceIds) {
      const n = String(v || '').trim().toLowerCase();
      if (n) ids.add(n);
    }
  }
  return ids;
}

/**
 * Check whether a candidate image or source ID is already present in durable history
 * (`published`, `queued`, or `rejected`).
 *
 * Preserves intentional same-day cross-posting: if `creativeId` AND `isoDate` match a
 * `queued`/`published` record for a DIFFERENT channel (e.g., Facebook -> Instagram on the same day),
 * the check allows it. Any reuse on a later day or of a rejected asset is blocked.
 */
export function checkMediaDuplicate(
  {
    fingerprints = null,
    sourceIds = [],
    creativeId = '',
    isoDate = '',
    channel = ''
  } = {},
  registry = null
) {
  const reg = registry || loadMediaRegistry();
  const candIds = normalizeSourceIds({ sourceIds });
  const normCreative = String(creativeId || '').trim();
  const normDate = String(isoDate || '').trim();
  const normChannel = String(channel || '').trim().toLowerCase();

  for (const rec of reg.records || []) {
    const status = String(rec.status || '').toLowerCase();
    if (!['published', 'queued', 'rejected'].includes(status)) continue;

    // Allow intentional same-day cross-posting of the exact same daily creative across FB <-> IG
    const isSameDayCrossPost =
      status !== 'rejected' &&
      normCreative &&
      normDate &&
      rec.creativeId === normCreative &&
      rec.isoDate === normDate &&
      normChannel &&
      Array.isArray(rec.channels) &&
      !rec.channels.map((c) => String(c).toLowerCase()).includes(normChannel);

    if (isSameDayCrossPost) continue;

    const recIds = normalizeSourceIds(rec);
    for (const id of candIds) {
      if (recIds.has(id)) {
        return {
          duplicate: true,
          matchType: 'source_id',
          matchedValue: id,
          matchedRecord: rec
        };
      }
    }

    if (fingerprints?.sha256 && rec.fingerprints?.sha256 && fingerprints.sha256 === rec.fingerprints.sha256) {
      return {
        duplicate: true,
        matchType: 'sha256',
        matchedValue: fingerprints.sha256,
        matchedRecord: rec
      };
    }

    if (fingerprints && rec.fingerprints) {
      const fullDist = hammingHex(fingerprints.dhashFull, rec.fingerprints.dhashFull);
      const coreDDist = hammingHex(fingerprints.dhashCore, rec.fingerprints.dhashCore);
      const coreADist = hammingHex(fingerprints.ahashCore, rec.fingerprints.ahashCore);

      if (fullDist <= FULL_DHASH_THRESHOLD) {
        return {
          duplicate: true,
          matchType: 'perceptual_dhash_full',
          hammingDistance: fullDist,
          matchedRecord: rec
        };
      }
      if (coreDDist <= CORE_DHASH_THRESHOLD || coreADist <= CORE_AHASH_THRESHOLD) {
        return {
          duplicate: true,
          matchType: coreDDist <= CORE_DHASH_THRESHOLD ? 'perceptual_dhash_core' : 'perceptual_ahash_core',
          hammingDistance: Math.min(coreDDist, coreADist),
          matchedRecord: rec
        };
      }
    }
  }

  return { duplicate: false };
}

export function upsertMediaRegistryRecord(record, { registryPath = MEDIA_REGISTRY_PATH } = {}) {
  const reg = loadMediaRegistry(registryPath);
  const idx = reg.records.findIndex(
    (r) =>
      (record.recordId && r.recordId === record.recordId) ||
      (record.creativeId && record.isoDate && r.creativeId === record.creativeId && r.isoDate === record.isoDate)
  );
  if (idx >= 0) {
    const existing = reg.records[idx];
    const channels = [...new Set([...(existing.channels || []), ...(record.channels || [])])];
    const sourceIds = [...new Set([...(existing.sourceIds || []), ...(record.sourceIds || [])])];
    reg.records[idx] = {
      ...existing,
      ...record,
      channels,
      sourceIds,
      updatedAtUtc: new Date().toISOString()
    };
  } else {
    reg.records.push({
      recordId: record.recordId || `rec-${crypto.randomBytes(6).toString('hex')}`,
      createdAtUtc: new Date().toISOString(),
      ...record
    });
  }
  return saveMediaRegistry(reg, registryPath);
}
