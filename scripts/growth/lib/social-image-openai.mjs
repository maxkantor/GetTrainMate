/**
 * OpenAI GPT Image provider for GetTrainMate daily Facebook & Instagram creatives.
 *
 * - Uses the OpenAI Images API (`POST /v1/images/generations`) with a configurable model ID
 *   (default `gpt-image-2.6-sunburst`; supports `gpt-image-2.6-flare` or any GPT Image model).
 * - Enforces explicit per-run and monthly USD budget caps (including retries).
 * - Fails closed when no budget cap is authorized or when a retry would exceed the cap,
 *   returning `{ ok: false, skipped: true, reason }` so the daily job records the reason
 *   and skips the image cleanly without falling back to stock photos.
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { assessPhotoQuality } from './social-image-bedrock.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.join(__dirname, '../../..');
export const OPENAI_SPEND_LEDGER_PATH = path.join(
  REPO_ROOT,
  'docs/growth/owned-social/openai-spend-ledger.json'
);

export const DEFAULT_OPENAI_IMAGE_MODEL = 'gpt-image-2.6-sunburst';
export const DEFAULT_OPENAI_IMAGE_SIZE = '1024x1536';
export const DEFAULT_OPENAI_IMAGE_QUALITY = 'medium';
export const DEFAULT_MAX_RETRIES = 1; // up to 2 total attempts (initial + 1 retry)

/** Official OpenAI GPT Image 2.6 token pricing (per 1M tokens, verified Dec 2026). */
export const OPENAI_IMAGE_PRICING = {
  textInputPerMillion: 5.0,
  imageInputPerMillion: 8.0,
  imageOutputPerMillion: 30.0
};

/**
 * Conservative pre-call cost estimate per image at 1024x1536 (includes prompt text tokens).
 * Used before making any paid API call so retries can never breach the authorized cap.
 */
export function estimateOpenAiImageCostUsd({
  model = DEFAULT_OPENAI_IMAGE_MODEL,
  size = DEFAULT_OPENAI_IMAGE_SIZE,
  quality = DEFAULT_OPENAI_IMAGE_QUALITY
} = {}) {
  const q = String(quality || 'medium').toLowerCase();
  const s = String(size || '1024x1536').toLowerCase();
  const isPortrait = s === '1024x1536' || s === '1536x1024';
  if (q === 'low') return isPortrait ? 0.025 : 0.026;
  if (q === 'medium') return isPortrait ? 0.042 : 0.045;
  if (q === 'high') return isPortrait ? 0.055 : 0.055;
  if (q === 'xhigh') return 0.098;
  if (q === 'max') return 0.22;
  return 0.055;
}

export function calculateOpenAiUsageCostUsd(usage = null, fallbackEstimate = 0.042) {
  if (!usage || typeof usage !== 'object') return fallbackEstimate;
  const textIn = Number(usage.input_tokens_details?.text_tokens ?? usage.input_tokens ?? 0);
  const imgIn = Number(usage.input_tokens_details?.image_tokens ?? 0);
  const imgOut = Number(usage.output_tokens ?? 0);
  if (textIn === 0 && imgIn === 0 && imgOut === 0) return fallbackEstimate;
  const usd =
    (textIn * OPENAI_IMAGE_PRICING.textInputPerMillion +
      imgIn * OPENAI_IMAGE_PRICING.imageInputPerMillion +
      imgOut * OPENAI_IMAGE_PRICING.imageOutputPerMillion) /
    1_000_000;
  return Math.round(usd * 100000) / 100000;
}

export function resolveOpenAiImageConfig(env = process.env) {
  const model = String(env.OPENAI_IMAGE_MODEL || DEFAULT_OPENAI_IMAGE_MODEL).trim();
  const size = String(env.OPENAI_IMAGE_SIZE || DEFAULT_OPENAI_IMAGE_SIZE).trim();
  const quality = String(env.OPENAI_IMAGE_QUALITY || DEFAULT_OPENAI_IMAGE_QUALITY).trim().toLowerCase();
  const monthlyCapRaw = env.OPENAI_IMAGE_MONTHLY_CAP_USD;
  const perRunCapRaw = env.OPENAI_IMAGE_PER_RUN_CAP_USD;
  const monthlyCapUsd = monthlyCapRaw !== undefined && monthlyCapRaw !== '' ? Number(monthlyCapRaw) : 0;
  const perRunCapUsd =
    perRunCapRaw !== undefined && perRunCapRaw !== ''
      ? Number(perRunCapRaw)
      : monthlyCapUsd > 0
        ? Math.min(0.25, monthlyCapUsd)
        : 0;
  const maxRetries = Math.max(0, Math.min(2, Number(env.OPENAI_IMAGE_MAX_RETRIES ?? DEFAULT_MAX_RETRIES)));
  return {
    apiKey: String(env.OPENAI_API_KEY || '').trim(),
    model,
    size,
    quality,
    monthlyCapUsd: Number.isFinite(monthlyCapUsd) ? monthlyCapUsd : 0,
    perRunCapUsd: Number.isFinite(perRunCapUsd) ? perRunCapUsd : 0,
    maxRetries
  };
}

export function loadOpenAiSpendLedger(ledgerPath = OPENAI_SPEND_LEDGER_PATH) {
  if (!fs.existsSync(ledgerPath)) {
    return { version: '2026-12-10-v1', entries: [] };
  }
  const parsed = JSON.parse(fs.readFileSync(ledgerPath, 'utf8'));
  return {
    version: parsed.version || '2026-12-10-v1',
    entries: Array.isArray(parsed.entries) ? parsed.entries : []
  };
}

export function saveOpenAiSpendLedger(ledger, ledgerPath = OPENAI_SPEND_LEDGER_PATH) {
  fs.mkdirSync(path.dirname(ledgerPath), { recursive: true });
  fs.writeFileSync(ledgerPath, JSON.stringify(ledger, null, 2) + '\n', 'utf8');
  return ledger;
}

export function getMonthSpendUsd(ledger, yearMonth) {
  const ym = String(yearMonth || new Date().toISOString().slice(0, 7));
  let total = 0;
  for (const e of ledger?.entries || []) {
    if (String(e.timestampUtc || '').startsWith(ym)) {
      total += Number(e.costUsd || 0);
    }
  }
  return Math.round(total * 100000) / 100000;
}

export function recordOpenAiSpendEntry(entry, { ledgerPath = OPENAI_SPEND_LEDGER_PATH } = {}) {
  const ledger = loadOpenAiSpendLedger(ledgerPath);
  ledger.entries.push({
    timestampUtc: new Date().toISOString(),
    ...entry
  });
  saveOpenAiSpendLedger(ledger, ledgerPath);
  return ledger;
}

/**
 * Daily-rotating cast profiles so couples visibly change every single day
 * (varied ethnicities, hair styles/colors, outfits, and ages 26-36).
 */
export const DAILY_COUPLE_PROFILES = [
  'a radiant Black athletic woman with braided hair in terracotta activewear and a handsome Hispanic fit man with short dark hair in a slate-blue performance tee',
  'an attractive East Asian athletic woman with sleek shoulder-length dark hair in sage-green activewear and a handsome Caucasian man with light brown hair and light stubble in a charcoal tank',
  'a fit Latina woman with wavy chestnut hair in a high ponytail wearing navy activewear and a handsome Black athletic man with a clean fade wearing an off-white training shirt',
  'a stylish blonde athletic woman with a sunlit messy bun in coral-rose activewear and a handsome South Asian fit man with neat dark hair in an olive performance tee',
  'a gorgeous Mediterranean woman with curly dark-brown hair in cream activewear and a handsome Scandinavian-looking athletic man with sandy-blonde hair in a dark-navy tee',
  'a vibrant South Asian athletic woman with long dark wavy hair in deep-plum activewear and a handsome East Asian fit man with modern textured black hair in a heather-gray tee',
  'an athletic auburn-haired woman with freckles in forest-green activewear and a handsome Middle Eastern fit man with dark wavy hair in a black athletic tee',
  'a fit mixed-race woman with voluminous natural curls in cobalt-blue activewear and a handsome athletic man with sun-kissed brown hair in a sand-colored training top',
  'a stylish Korean-American athletic woman in minimalist black-and-white activewear and a handsome Latino fit man with curly dark hair in a burgundy performance tee',
  'a radiant blonde woman with a braided ponytail in soft-lavender activewear and a handsome athletic Black man with short locs in a forest-green athletic shirt'
];

const DAILY_SCENES_BY_MODE = {
  TRAIN: [
    {
      sport: 'gym',
      headline: 'TRAIN HARD.\nCONNECT NATURALLY.',
      activity: 'performing a kettlebell partner drill in a sunlit modern gym, with one partner crouching beside the other to coach form and spot the set'
    },
    {
      sport: 'boxing',
      headline: 'PUSH EACH OTHER.\nSTAY CONSISTENT.',
      activity: 'doing a partner focus-mitt boxing drill in a warm, sunlit athletic studio, exchanging sharp combos and encouraging smiles'
    },
    {
      sport: 'strength',
      headline: 'BETTER SETS.\nREAL CONNECTION.',
      activity: 'training together at a dumbbell rack in a bright loft gym, one partner actively spotting and coaching the other through an overhead press'
    },
    {
      sport: 'running',
      headline: 'PACE EACH OTHER.\nGO FURTHER.',
      activity: 'running side-by-side during a golden-hour track interval workout, timing splits and trading motivated smiles mid-stride'
    },
    {
      sport: 'functional',
      headline: 'SHOW UP TOGETHER.\nLEVEL UP.',
      activity: 'doing a shared medicine-ball partner core drill on sunlit turf, passing the ball with crisp athletic form and genuine energy'
    }
  ],
  VIBE: [
    {
      sport: 'pickleball',
      headline: 'SAME COURT.\nNEW CONNECTION.',
      activity: 'a close courtside view of an attractive mixed doubles pair interacting dynamically during a sunlit outdoor pickleball point, holding realistic pickleball paddles in athletic ready position with electric teamwork'
    },
    {
      sport: 'tennis',
      headline: 'GOOD RALLY.\nGOOD COMPANY.',
      activity: 'a close courtside view of a stylish mixed doubles tennis pair tapping rackets and smiling between points on a warm golden-hour outdoor court'
    },
    {
      sport: 'volleyball',
      headline: 'PLAY HARD.\nVIBE AFTER.',
      activity: 'a close candid shot of an athletic man and woman high-fiving with big smiles mid-game on a sunlit sand beach volleyball court, net and warm sunset light behind them'
    },
    {
      sport: 'cycling',
      headline: 'RIDE TOGETHER.\nMEET YOUR PEOPLE.',
      activity: 'two smiling athletic riders cruising side-by-side on road bikes along a sunlit scenic coastal path during a weekend group ride, both faces clearly visible'
    },
    {
      sport: 'hiking',
      headline: 'TRAIL FIRST.\nCOFFEE AFTER.',
      activity: 'two energetic, smiling adults in modern trail gear walking side-by-side along a sunlit mountain overlook trail, sharing a laugh with scenic hills behind them'
    }
  ],
  DATE: [
    {
      sport: 'outdoor_walk',
      headline: 'START ACTIVE.\nSEE WHERE IT GOES.',
      activity: 'walking side-by-side along a golden-hour waterfront park path in modern athleisure after a workout, turning toward each other laughing with visible chemistry and a soft skyline behind them'
    },
    {
      sport: 'tennis',
      headline: 'START WITH A RALLY.\nSEE WHAT CLICKS.',
      activity: 'sharing a casual golden-hour outdoor tennis outing, walking courtside with rackets in hand and looking at each other with warm genuine chemistry'
    },
    {
      sport: 'cycling',
      headline: 'WEEKEND RIDE.\nREAL CHEMISTRY.',
      activity: 'sharing a relaxed sunlit park bike ride on casual city bikes, smiling warmly at each other with dappled golden trees behind them'
    },
    {
      sport: 'running',
      headline: 'START WITH A RUN.\nSTAY FOR THE VIBE.',
      activity: 'cooling down together on a light golden-hour jog along a scenic tree-lined riverfront path, looking at each other mid-laugh with effortless chemistry'
    },
    {
      sport: 'pickleball',
      headline: 'ONE GAME.\nNO AWKWARD SMALL TALK.',
      activity: 'sharing a casual late-afternoon pickleball game at a sunlit neighborhood park court, smiling warmly across the sideline with paddles in hand'
    }
  ]
};

function dateRotationIndex(isoDate = '', salt = '') {
  const clean = String(isoDate || new Date().toISOString().slice(0, 10)).replace(/[^0-9]/g, '');
  let h = 2166136261;
  const key = `${clean}:${salt}`;
  for (let i = 0; i < key.length; i++) {
    h ^= key.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return Math.abs(h) >>> 0;
}

export function selectDailyCoupleProfile(isoDate = '', mode = 'TRAIN') {
  const cleanDate = String(isoDate || new Date().toISOString().slice(0, 10)).replace(/[^0-9]/g, '');
  const dayNum = Number(cleanDate.slice(-4)) || dateRotationIndex(cleanDate, 'day');
  const modeOffset = mode === 'VIBE' ? 3 : mode === 'DATE' ? 6 : 0;
  const idx = (dayNum + modeOffset) % DAILY_COUPLE_PROFILES.length;
  return {
    coupleIndex: idx,
    coupleDescription: DAILY_COUPLE_PROFILES[idx]
  };
}

export function resolveOpenAiSceneMeta(mode = 'TRAIN', isoDate = '') {
  const m = String(mode || 'TRAIN').toUpperCase();
  const list = DAILY_SCENES_BY_MODE[m] || DAILY_SCENES_BY_MODE.TRAIN;
  const cleanDate = String(isoDate || new Date().toISOString().slice(0, 10)).replace(/[^0-9]/g, '');
  const dayNum = Number(cleanDate.slice(-4)) || dateRotationIndex(cleanDate, m);
  const chosen = list[dayNum % list.length];
  const { coupleIndex, coupleDescription } = selectDailyCoupleProfile(isoDate, m);
  return {
    sport: chosen.sport,
    headline: chosen.headline,
    activity: chosen.activity,
    coupleIndex,
    coupleDescription
  };
}

/**
 * Style-referenced prompt builder matching the approved Sep 16 / Sep 18 GetTrainMate look:
 * warm golden-hour natural sunlight, shallow depth of field, attractive athletic adults,
 * visible chemistry, realistic sports form, full-bleed 4:5 mobile framing, ZERO text in image.
 * Rotates couple appearance, outfits, and activity every single day.
 */
export function buildOpenAiScenePrompt({ mode = 'TRAIN', sport = '', scene = '', isoDate = '' } = {}) {
  const m = String(mode || 'TRAIN').toUpperCase();
  const meta = resolveOpenAiSceneMeta(m, isoDate);
  const baseStyle =
    'Candid editorial lifestyle photography in the style of a premium modern fitness & social app campaign. ' +
    'Shot on 35mm lens, shallow depth of field, warm golden-hour natural light, crisp skin texture, authentic athletic attire, ' +
    'natural human proportions, anatomically accurate hands and fingers, realistic sports equipment, clean uncluttered background. ' +
    'Full-bleed vertical portrait framing with clean breathing room in the lower 24% of the frame for typography, ' +
    'both subjects centered in the upper-middle two-thirds so faces and eyes are completely legible on a smartphone screen. ' +
    'Strictly NO text, NO logos, NO watermarks, NO UI, NO borders, NO split-screen.';

  if (scene) {
    return `${scene} Featuring ${meta.coupleDescription}. ${baseStyle}`;
  }

  return (
    `Featuring ${meta.coupleDescription} (both adults in their late 20s to early 30s, both faces clearly visible in frame, genuine natural smiles and visible chemistry): ` +
    `${meta.activity}. ${baseStyle}`
  );
}

export function buildOpenAiCaption({ mode = 'TRAIN', sport = '', language = 'en' } = {}) {
  const m = String(mode || 'TRAIN').toUpperCase();
  const lang = String(language || 'en').toLowerCase().slice(0, 2);
  const footer =
    lang === 'es'
      ? 'GetTrainMate. Sin coincidencias garantizadas — tú decides con quién quedar.'
      : lang === 'ru'
        ? 'GetTrainMate. Совпадения не гарантируем — вы сами решаете, с кем общаться.'
        : 'GetTrainMate. No guaranteed matches — you decide who you meet.';

  const bodies = {
    TRAIN: {
      en: 'Showing up is easier when someone pushes your pace and spots the last set. Find a training partner near you on GetTrainMate.\n\n{{url}}',
      es: 'Entrenar rinde más cuando alguien te acompaña en cada serie. Encuentra un compañero de entreno cerca en GetTrainMate.\n\n{{url}}',
      ru: 'Тренироваться проще, когда рядом напарник на каждый подход. Найдите партнёра по тренировкам в GetTrainMate.\n\n{{url}}'
    },
    VIBE: {
      en: 'Good rallies and easy teamwork make pickleball one of the best ways to meet active people nearby. Find local doubles games and social plans on GetTrainMate.\n\n{{url}}',
      es: 'Un buen partido de dobles de pickleball es una de las mejores formas de conocer gente activa cerca. Encuentra planes locales en GetTrainMate.\n\n{{url}}',
      ru: 'Парная игра в пиклбол — отличный способ познакомиться с активными людьми рядом. Ищите локальные игры в GetTrainMate.\n\n{{url}}'
    },
    DATE: {
      en: 'Start with a sunlit run or park walk instead of small talk across a table. Meet active people near you on GetTrainMate.\n\n{{url}}',
      es: 'Empieza con una caminata o trote al aire libre en lugar de la misma charla de siempre. Conoce gente activa cerca en GetTrainMate.\n\n{{url}}',
      ru: 'Начните с пробежки или прогулки в парке вместо скучной беседы за столиком. Знакомьтесь с активными людьми в GetTrainMate.\n\n{{url}}'
    }
  };

  const body = bodies[m]?.[lang] || bodies[m]?.en || bodies.TRAIN.en;
  return `${body}\n\n${footer}`;
}

/**
 * Generate an image via OpenAI Images API with strict pre-call budget checks (including retries).
 */
export async function generateOpenAiSocialPhoto({
  mode = 'TRAIN',
  sport = '',
  scene = '',
  isoDate = '',
  contentId = '',
  env = process.env,
  fetchImpl = globalThis.fetch,
  sharpImpl = null,
  ledgerPath = OPENAI_SPEND_LEDGER_PATH,
  timeoutMs = 90000
} = {}) {
  const cfg = resolveOpenAiImageConfig(env);
  if (!cfg.apiKey) {
    return { ok: false, skipped: true, reason: 'openai_api_key_missing' };
  }
  if (cfg.monthlyCapUsd <= 0 || cfg.perRunCapUsd <= 0) {
    return {
      ok: false,
      skipped: true,
      reason: 'openai_budget_cap_not_authorized',
      model: cfg.model,
      estimatedUnitCostUsd: estimateOpenAiImageCostUsd(cfg)
    };
  }

  const unitEstimate = estimateOpenAiImageCostUsd(cfg);
  const yearMonth = String(isoDate || '').length >= 7
    ? `${isoDate.slice(0, 4)}-${isoDate.slice(5, 7)}`
    : new Date().toISOString().slice(0, 7);
  const ledger = loadOpenAiSpendLedger(ledgerPath);
  const monthSpentStart = getMonthSpendUsd(ledger, yearMonth);

  const prompt = buildOpenAiScenePrompt({ mode, sport, scene, isoDate });
  let runSpentUsd = 0;
  let attempts = 0;
  let lastError = 'openai_generation_failed';

  const maxAttempts = 1 + cfg.maxRetries;
  for (let attempt = 1; attempt <= maxAttempts; attempt++) {
    if (runSpentUsd + unitEstimate > cfg.perRunCapUsd + 1e-9) {
      return {
        ok: false,
        skipped: true,
        reason: `openai_per_run_budget_exceeded:${runSpentUsd.toFixed(4)}/${cfg.perRunCapUsd.toFixed(2)}`,
        model: cfg.model,
        attempts,
        runSpentUsd
      };
    }
    if (monthSpentStart + runSpentUsd + unitEstimate > cfg.monthlyCapUsd + 1e-9) {
      return {
        ok: false,
        skipped: true,
        reason: `openai_monthly_budget_exceeded:${(monthSpentStart + runSpentUsd).toFixed(4)}/${cfg.monthlyCapUsd.toFixed(2)}`,
        model: cfg.model,
        attempts,
        runSpentUsd
      };
    }

    attempts = attempt;
    const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
    const timer = controller ? setTimeout(() => controller.abort(), timeoutMs) : null;
    try {
      const res = await fetchImpl('https://api.openai.com/v1/images/generations', {
        method: 'POST',
        headers: {
          Authorization: `Bearer ${cfg.apiKey}`,
          'Content-Type': 'application/json'
        },
        body: JSON.stringify({
          model: cfg.model,
          prompt,
          size: cfg.size,
          quality: cfg.quality,
          output_format: 'jpeg',
          n: 1
        }),
        ...(controller ? { signal: controller.signal } : {})
      });
      const json = await res.json().catch(() => ({}));
      if (!res.ok) {
        lastError = `openai_http_${res.status}:${json?.error?.message || 'request_failed'}`;
        continue;
      }
      const b64 = json?.data?.[0]?.b64_json;
      if (!b64) {
        lastError = 'openai_missing_b64_json';
        continue;
      }

      const costUsd = calculateOpenAiUsageCostUsd(json.usage, unitEstimate);
      runSpentUsd = Math.round((runSpentUsd + costUsd) * 100000) / 100000;
      recordOpenAiSpendEntry(
        {
          model: cfg.model,
          size: cfg.size,
          quality: cfg.quality,
          mode,
          contentId,
          attempt,
          costUsd,
          usage: json.usage || null
        },
        { ledgerPath }
      );

      const buffer = Buffer.from(b64, 'base64');
      const qualityCheck = await assessPhotoQuality(buffer, sharpImpl);
      if (!qualityCheck.ok) {
        lastError = `openai_quality_failed:${qualityCheck.reason}`;
        continue;
      }

      return {
        ok: true,
        skipped: false,
        provider: 'openai',
        modelId: cfg.model,
        size: cfg.size,
        quality: cfg.quality,
        prompt,
        buffer,
        attempts,
        costUsd: runSpentUsd,
        usage: json.usage || null,
        monthSpentUsd: Math.round((monthSpentStart + runSpentUsd) * 100000) / 100000,
        monthlyCapUsd: cfg.monthlyCapUsd,
        perRunCapUsd: cfg.perRunCapUsd
      };
    } catch (err) {
      lastError = err instanceof Error ? err.message : 'openai_fetch_error';
    } finally {
      if (timer) clearTimeout(timer);
    }
  }

  return {
    ok: false,
    skipped: true,
    reason: lastError,
    model: cfg.model,
    attempts,
    runSpentUsd
  };
}
