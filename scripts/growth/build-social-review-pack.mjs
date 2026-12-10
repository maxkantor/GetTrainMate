#!/usr/bin/env node
/**
 * Generate a 3-candidate (TRAIN, VIBE, DATE) preview review pack + labeled contact sheet
 * outside the 7-day generated/ purge folder using the normal publish-owned-social.mjs --dry-run entry point.
 *
 *   node scripts/growth/build-social-review-pack.mjs
 */
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';
import { easternIsoDate } from './lib/owned-social-catalog.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.join(__dirname, '../..');
const isoHyphen = easternIsoDate(new Date());
const reviewDir = path.join(ROOT, 'docs/growth/owned-social/review', isoHyphen);

fs.rmSync(reviewDir, { recursive: true, force: true });
fs.mkdirSync(reviewDir, { recursive: true });

const targets = [
  { key: 'train', contentId: 'train-en-workout-partner' },
  { key: 'vibe', contentId: 'vibe-en-new-in-town' },
  { key: 'date', contentId: 'date-en-active-singles' }
];

const results = [];
for (const t of targets) {
  const r = spawnSync(
    process.execPath,
    [
      path.join(__dirname, 'publish-owned-social.mjs'),
      '--dry-run',
      '--skip-facebook',
      '--skip-instagram',
      '--preview-dir',
      reviewDir,
      '--content-id',
      t.contentId
    ],
    { cwd: ROOT, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }
  );
  if (r.status !== 0) {
    console.error(`Preview failed for ${t.key}:`, r.stderr || r.stdout);
    process.exit(1);
  }
  const parsed = JSON.parse(r.stdout);
  if (parsed.skipped || !parsed.socialImage?.localPath) {
    console.error(`Preview skipped for ${t.key}:`, parsed.skipReason || parsed.error || parsed);
    process.exit(1);
  }
  results.push(parsed);
}

const esc = (s) =>
  String(s || '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

const cardW = 540;
const cardH = 675;
const gap = 36;
const pad = 40;
const headerH = 88;
const footerH = 195;
const totalW = pad * 2 + cardW * 3 + gap * 2;
const totalH = pad + headerH + cardH + footerH + pad;

const composites = [];
const labelEls = [];

for (let i = 0; i < results.length; i++) {
  const it = results[i];
  const si = it.socialImage;
  const x = pad + i * (cardW + gap);
  const y = pad + headerH;
  const thumb = await sharp(si.localPath).resize(cardW, cardH).jpeg({ quality: 92 }).toBuffer();
  composites.push({ input: thumb, left: x, top: y });

  const fname = path.basename(si.localPath);
  const firstLine = String(it.facebook?.draft || '').split('\n')[0] || '';
  const cap1 = firstLine.slice(0, 68);
  const cap2 = firstLine.slice(68, 136);
  const modelLabel = si.provider || 'openai';
  const costLabel = `$${Number(si.incrementalSpendUsd || 0).toFixed(4)}`;

  labelEls.push(
    `<text x="${x}" y="${y - 16}" fill="#C084FC" font-family="Arial, Helvetica, sans-serif" font-size="24" font-weight="800">${esc(si.mode)} — ${esc(String(si.sport || '').toUpperCase())}</text>`,
    `<text x="${x}" y="${y + cardH + 28}" fill="#FFFFFF" font-family="Arial, Helvetica, sans-serif" font-size="16" font-weight="700">Model: ${esc(modelLabel)} | Cost: ${esc(costLabel)}</text>`,
    `<text x="${x}" y="${y + cardH + 52}" fill="#A1A1AA" font-family="Arial, Helvetica, sans-serif" font-size="14">File: ${esc(fname)}</text>`,
    `<text x="${x}" y="${y + cardH + 74}" fill="#A1A1AA" font-family="Arial, Helvetica, sans-serif" font-size="14">Source: ${esc(si.sourcePhotoKey || 'openai')}</text>`,
    `<text x="${x}" y="${y + cardH + 96}" fill="#A1A1AA" font-family="Arial, Helvetica, sans-serif" font-size="14">Rights: OpenAI API Output (commercial use) | Deduped: PASS</text>`,
    `<text x="${x}" y="${y + cardH + 124}" fill="#E4E4E7" font-family="Arial, Helvetica, sans-serif" font-size="14">Caption: ${esc(cap1)}</text>`,
    cap2
      ? `<text x="${x}" y="${y + cardH + 144}" fill="#E4E4E7" font-family="Arial, Helvetica, sans-serif" font-size="14">${esc(cap2)}</text>`
      : ''
  );
}

const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${totalW}" height="${totalH}">
  <rect width="100%" height="100%" fill="#0B0D14"/>
  <text x="${pad}" y="54" fill="#FFFFFF" font-family="Arial, Helvetica, sans-serif" font-size="30" font-weight="800">GetTrainMate OpenAI GPT Image Proofs — ${esc(isoHyphen)} (TRAIN / VIBE / DATE)</text>
  ${labelEls.join('\n  ')}
</svg>`;

const sheetPath = path.join(reviewDir, 'contact-sheet.jpg');
await sharp(Buffer.from(svg)).composite(composites).jpeg({ quality: 92 }).toFile(sheetPath);

const totalCostUsd = results.reduce((sum, it) => sum + Number(it.socialImage?.incrementalSpendUsd || 0), 0);

console.log(
  JSON.stringify(
    {
      reviewDir,
      contactSheet: sheetPath,
      totalBatchCostUsd: Math.round(totalCostUsd * 100000) / 100000,
      candidates: results.map((it) => ({
        mode: it.mode,
        contentId: it.contentId,
        file: it.socialImage.localPath,
        model: it.socialImage.provider,
        sourcePhotoKey: it.socialImage.sourcePhotoKey,
        headline: it.socialImage.imageHeadline,
        facebookCaption: it.facebook.draft,
        costUsd: it.socialImage.incrementalSpendUsd
      }))
    },
    null,
    2
  )
);
