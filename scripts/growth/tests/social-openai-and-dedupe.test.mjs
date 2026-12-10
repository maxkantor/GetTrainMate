import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import sharp from 'sharp';
import {
  DEFAULT_OPENAI_IMAGE_MODEL,
  buildOpenAiCaption,
  buildOpenAiScenePrompt,
  calculateOpenAiUsageCostUsd,
  estimateOpenAiImageCostUsd,
  generateOpenAiSocialPhoto
} from '../lib/social-image-openai.mjs';
import {
  MEDIA_REGISTRY_PATH,
  checkMediaDuplicate,
  computeImageFingerprints,
  loadMediaRegistry
} from '../lib/social-media-registry.mjs';
import { SOCIAL_IMAGE_PROVIDER } from '../lib/social-image-generator.mjs';
import { GROWTH_SSM_MAP } from '../load-ssm-secrets-into-env.mjs';

test('daily social image provider defaults to openai (no automatic stock selection) and SSM loads OpenAI secrets', () => {
  assert.equal(SOCIAL_IMAGE_PROVIDER, 'openai');
  assert.equal(DEFAULT_OPENAI_IMAGE_MODEL, 'gpt-image-2.6-sunburst');
  const envNames = GROWTH_SSM_MAP.map(([envName]) => envName);
  assert.ok(envNames.includes('OPENAI_API_KEY'));
  assert.ok(envNames.includes('OPENAI_IMAGE_MODEL'));
  assert.ok(envNames.includes('OPENAI_IMAGE_MONTHLY_CAP_USD'));
  assert.ok(envNames.includes('OPENAI_IMAGE_PER_RUN_CAP_USD'));
});

test('OpenAI provider fails closed when no budget cap is authorized (never makes paid call)', async () => {
  let called = 0;
  const res = await generateOpenAiSocialPhoto({
    mode: 'TRAIN',
    isoDate: '2026-12-10',
    env: { OPENAI_API_KEY: 'sk-test-only' },
    fetchImpl: async () => {
      called++;
      throw new Error('should not call OpenAI without authorized budget cap');
    }
  });
  assert.equal(res.ok, false);
  assert.equal(res.skipped, true);
  assert.equal(res.reason, 'openai_budget_cap_not_authorized');
  assert.equal(called, 0);
});

test('OpenAI provider enforces per-run and monthly caps including retries and calculates token cost', async () => {
  const tmpLedger = path.join(os.tmpdir(), `gtm-spend-test-${Date.now()}.json`);
  const validImg = await sharp({
    create: { width: 1024, height: 1536, channels: 3, background: { r: 120, g: 90, b: 70 } }
  })
    .jpeg({ quality: 85 })
    .toBuffer();

  // Cost calculation from usage
  const usd = calculateOpenAiUsageCostUsd({ input_tokens: 100, output_tokens: 1347 });
  assert.ok(usd > 0.04 && usd < 0.042, `Unexpected cost: ${usd}`);
  assert.ok(estimateOpenAiImageCostUsd({ size: '1024x1536', quality: 'medium' }) >= 0.04);

  // Per-run cap too small for a retry: 1st call returns tiny bad image, 2nd retry blocked by per-run cap
  let calls = 0;
  const tinyBad = await sharp({
    create: { width: 64, height: 64, channels: 3, background: { r: 0, g: 0, b: 0 } }
  })
    .jpeg()
    .toBuffer();

  const res = await generateOpenAiSocialPhoto({
    mode: 'VIBE',
    isoDate: '2026-12-10',
    ledgerPath: tmpLedger,
    env: {
      OPENAI_API_KEY: 'sk-test',
      OPENAI_IMAGE_MODEL: 'gpt-image-2.6-flare',
      OPENAI_IMAGE_QUALITY: 'medium',
      OPENAI_IMAGE_MONTHLY_CAP_USD: '5.00',
      OPENAI_IMAGE_PER_RUN_CAP_USD: '0.06',
      OPENAI_IMAGE_MAX_RETRIES: '2'
    },
    fetchImpl: async () => {
      calls++;
      return {
        ok: true,
        status: 200,
        json: async () => ({
          data: [{ b64_json: (calls === 1 ? tinyBad : validImg).toString('base64') }],
          usage: { input_tokens: 80, output_tokens: 1347 }
        })
      };
    }
  });
  assert.equal(res.ok, false);
  assert.equal(res.skipped, true);
  assert.match(res.reason, /openai_per_run_budget_exceeded/);
  assert.equal(calls, 1);
  fs.rmSync(tmpLedger, { force: true });
});

test('OpenAI prompts and captions cover TRAIN, VIBE, and DATE and rotate couples every day', () => {
  for (const mode of ['TRAIN', 'VIBE', 'DATE']) {
    const prompt = buildOpenAiScenePrompt({ mode, isoDate: '20261210' });
    assert.match(prompt, /NO text/i);
    const caption = buildOpenAiCaption({ mode, language: 'en' });
    assert.match(caption, /No guaranteed matches/i);
  }
  // Verify couples & prompts strictly change across 5 consecutive days
  const days = ['20261210', '20261211', '20261212', '20261213', '20261214'];
  const trainPrompts = new Set(days.map((d) => buildOpenAiScenePrompt({ mode: 'TRAIN', isoDate: d })));
  assert.equal(trainPrompts.size, 5, 'Consecutive days must produce distinct couples & scenes');
  // Verify same day across TRAIN, VIBE, DATE also uses distinct couples
  const sameDay = new Set(['TRAIN', 'VIBE', 'DATE'].map((m) => buildOpenAiScenePrompt({ mode: m, isoDate: '20261210' })));
  assert.equal(sameDay.size, 3);
});

test('Durable media registry blocks rejected & published images, including cropped + overlaid copies, while allowing same-day FB+IG cross-posting', async () => {
  const reg = loadMediaRegistry(MEDIA_REGISTRY_PATH);
  assert.ok(reg.records.length >= 3, 'Registry must be seeded with rejected & published assets');

  // 1. Exact attempt to queue an already-published / rejected image from the Dec 9 batch
  const rejectedPath = 'docs/growth/owned-social/review/2026-12-09/train-stock-train-partner-coaching-gym.jpg';
  assert.ok(fs.existsSync(rejectedPath), 'Rejected preview fixture missing');
  const exactBuf = fs.readFileSync(rejectedPath);
  const exactFp = await computeImageFingerprints(exactBuf);
  const exactCheck = checkMediaDuplicate(
    { fingerprints: exactFp, sourceIds: ['stock-train-partner-coaching-gym'], creativeId: 'test:20261210', isoDate: '20261210', channel: 'facebook' },
    reg
  );
  assert.equal(exactCheck.duplicate, true, 'Exact rejected image MUST be blocked');

  // 2. Retry the same image with a crop AND a brand-new overlay + resize (and NO source ID)
  const overlaySvg = Buffer.from(
    '<svg xmlns="http://www.w3.org/2000/svg" width="900" height="1125">' +
      '<rect x="0" y="880" width="900" height="245" fill="rgba(0,0,0,0.75)"/>' +
      '<text x="40" y="990" fill="#FFFFFF" font-size="44" font-family="Arial">BRAND NEW OVERLAY TEXT</text>' +
      '</svg>'
  );
  const croppedOverlaidBuf = await sharp(exactBuf)
    .extract({ left: 30, top: 30, width: 1020, height: 1275 })
    .resize(900, 1125)
    .composite([{ input: overlaySvg, top: 0, left: 0 }])
    .jpeg({ quality: 82 })
    .toBuffer();
  const modifiedFp = await computeImageFingerprints(croppedOverlaidBuf);
  const modifiedCheck = checkMediaDuplicate(
    { fingerprints: modifiedFp, sourceIds: [], creativeId: 'test-mod:20261210', isoDate: '20261210', channel: 'facebook' },
    reg
  );
  assert.equal(modifiedCheck.duplicate, true, 'Cropped + overlaid copy MUST be blocked by perceptual fingerprint');
  assert.match(modifiedCheck.matchType, /perceptual_/);

  // 3. Same-day intentional cross-posting (Facebook -> Instagram) is ALLOWED, later day is BLOCKED
  const synthReg = {
    records: [
      {
        recordId: 'pub-20261210-train',
        status: 'published',
        creativeId: 'train-en-workout-partner:20261210',
        isoDate: '20261210',
        channels: ['facebook'],
        sourceIds: ['openai:gpt-image-2.6-sunburst:abc123'],
        fingerprints: exactFp
      }
    ]
  };
  const sameDayIg = checkMediaDuplicate(
    {
      fingerprints: exactFp,
      sourceIds: ['openai:gpt-image-2.6-sunburst:abc123'],
      creativeId: 'train-en-workout-partner:20261210',
      isoDate: '20261210',
      channel: 'instagram'
    },
    synthReg
  );
  assert.equal(sameDayIg.duplicate, false, 'Same-day FB -> IG cross-post must be allowed');

  const nextDayReuse = checkMediaDuplicate(
    {
      fingerprints: exactFp,
      sourceIds: ['openai:gpt-image-2.6-sunburst:abc123'],
      creativeId: 'train-en-workout-partner:20261211',
      isoDate: '20261211',
      channel: 'facebook'
    },
    synthReg
  );
  assert.equal(nextDayReuse.duplicate, true, 'Later-day reuse of the same creative MUST be blocked');
});
