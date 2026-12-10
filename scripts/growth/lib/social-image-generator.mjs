/**
 * GetTrainMate social image generator.
 *
 * Daily production sourcing order ($0 incremental image spend):
 *   1. owned               — Approved candid photos owned by GetTrainMate
 *   2. verified_free_stock — Approved free candid action shots with verified commercial-use rights
 *   3. approved_fallback   — Approved GetTrainMate app screenshot or branded graphic
 *   4. skip                — If no approved unused asset or fallback is available, skip and log why
 *
 * Explicit opt-in only:
 *   SOCIAL_IMAGE_PROVIDER=bedrock — invokes Bedrock image generation when explicitly enabled.
 *   SOCIAL_IMAGE_PROVIDER=stock   — legacy Unsplash diagnostic path.
 */
import crypto from 'node:crypto';
import { buildImageConcept } from './social-image-concept.mjs';
import { composeSocialImageFromPhoto } from './social-image-photo-compose.mjs';
import { logSocialImageEvent } from './social-image-logger.mjs';
import { buildSocialImageKey, saveLocalSocialImage, uploadAndVerifySocialImageBuffer } from './social-image-storage.mjs';
import { assessCreativeProductFit } from './social-creative-quality.mjs';
import { assessCreativeStandard } from './social-creative-standard.mjs';
import {
  resolveShortPostHeadline,
  resolveSourcedAssetBuffer,
  selectSourcedAsset
} from './social-asset-pool.mjs';
import { generateOpenAiSocialPhoto, resolveOpenAiSceneMeta } from './social-image-openai.mjs';
import { checkMediaDuplicate, computeImageFingerprints, loadMediaRegistry } from './social-media-registry.mjs';

export const SOCIAL_IMAGE_PROVIDER = (process.env.SOCIAL_IMAGE_PROVIDER || 'openai').toLowerCase();

function evaluateCreativeGate(concept, photo = {}) {
  const actualScene = photo.scene || concept.visualConcept || concept.photoPrompt;
  const payload = {
    mode: concept.mode,
    sport: concept.sport,
    stage: concept.stage,
    stockPhotoId: photo.stockPhotoId || concept.stockPhotoId,
    scene: actualScene,
    photoPrompt: photo.scene ? '' : concept.photoPrompt,
    visualConcept: photo.scene ? '' : concept.visualConcept,
    imageHeadline: concept.imageHeadline
  };
  const product = assessCreativeProductFit(payload);
  if (!product.ok) return product;
  return assessCreativeStandard(payload);
}

async function tryBedrock(concept, { sharpImpl } = {}) {
  const { generateBedrockPhoto } = await import('./social-image-bedrock.mjs');
  const result = await generateBedrockPhoto(concept, {
    seed: concept.backgroundSeed,
    sharpImpl,
    maxAttempts: 6
  });
  if (result?.ok) {
    return { ...result, provider: 'bedrock' };
  }
  return { ok: false, error: result?.error || 'bedrock_generation_failed', provider: 'bedrock' };
}

async function tryCuratedAssetPool(
  concept,
  { isoDate, publishedLogEntries = [], recentEntries = [], sharpImpl, fetchImpl, assetPool = null } = {}
) {
  const failedIds = [];
  let lastError = '';

  for (let attempt = 0; attempt < 8; attempt++) {
    const picked = selectSourcedAsset({
      mode: concept.mode,
      isoDate,
      contentId: concept.contentId,
      activity: concept.semanticActivity || concept.sport,
      publishedLogEntries,
      recentEntries,
      excludeAssetIds: failedIds,
      pool: assetPool
    });

    if (!picked.ok || picked.skipped || !picked.asset) {
      return {
        ok: false,
        skipped: true,
        skipReason: picked.reason || lastError || 'no_approved_media_available',
        provider: 'curated',
        tierDiagnostics: picked.tierDiagnostics || []
      };
    }

    const asset = picked.asset;
    const resolved = await resolveSourcedAssetBuffer(asset, { fetchImpl, sharpImpl });
    if (!resolved.ok || !resolved.buffer?.length) {
      failedIds.push(asset.assetId);
      lastError = `${asset.assetId}:${resolved.error || 'resolve_failed'}`;
      logSocialImageEvent('SocialImageAssetRejected', {
        mode: concept.mode,
        contentId: concept.contentId,
        assetId: asset.assetId,
        sourceTier: asset.sourceTier,
        reason: resolved.error || 'resolve_failed'
      });
      continue;
    }

    return {
      ok: true,
      buffer: resolved.buffer,
      provider: asset.sourceTier === 'approved_fallback' ? 'approved_fallback' : asset.provider || asset.sourceTier,
      modelId: asset.sourceTier === 'approved_fallback' ? 'approved_fallback' : `${asset.sourceTier}:${asset.provider || 'local'}`,
      asset,
      sourceUrl: resolved.sourceUrl,
      stockPhotoId: asset.assetId,
      scene: asset.scene,
      fallback: asset.sourceTier === 'approved_fallback',
      incrementalSpendUsd: 0
    };
  }

  return {
    ok: false,
    skipped: true,
    skipReason: `no_approved_media_resolved:${lastError || 'exhausted'}`,
    provider: 'curated'
  };
}

async function tryOpenAi(concept, { isoDate, fetchImpl, sharpImpl } = {}) {
  const result = await generateOpenAiSocialPhoto({
    mode: concept.mode,
    sport: concept.sport,
    scene: concept.customScene || '',
    isoDate,
    contentId: concept.contentId,
    fetchImpl,
    sharpImpl
  });
  if (result?.ok) {
    return {
      ...result,
      provider: 'openai',
      fallback: false,
      incrementalSpendUsd: result.costUsd
    };
  }
  return {
    ok: false,
    skipped: true,
    skipReason: result?.reason || 'openai_generation_failed',
    provider: 'openai',
    modelId: result?.model || '',
    incrementalSpendUsd: result?.runSpentUsd ?? 0
  };
}

async function generatePhotoBuffer(
  concept,
  { isoDate, activity, publishedLogEntries = [], recentEntries = [], sharpImpl, fetchImpl, assetPool = null } = {}
) {
  const providerMode = (process.env.SOCIAL_IMAGE_PROVIDER || SOCIAL_IMAGE_PROVIDER || 'openai').toLowerCase();

  if (providerMode === 'procedural') {
    return { ok: false, error: 'procedural_disabled_for_social_quality', provider: 'procedural' };
  }

  if (providerMode === 'openai') {
    return tryOpenAi(concept, { isoDate, fetchImpl, sharpImpl });
  }

  if (providerMode === 'bedrock') {
    const bedrock = await tryBedrock(concept, { sharpImpl });
    if (bedrock.ok) {
      const fit = evaluateCreativeGate(concept, {
        scene: concept.visualConcept || concept.photoPrompt
      });
      if (fit.ok) return bedrock;
      logSocialImageEvent('SocialImageRejected', {
        mode: concept.mode,
        contentId: concept.contentId,
        reason: fit.reason,
        provider: 'bedrock',
        score: fit.score || null
      });
      return { ok: false, error: fit.reason, provider: 'bedrock' };
    }
    return {
      ok: false,
      error: bedrock.error || 'bedrock_generation_failed',
      provider: 'bedrock'
    };
  }

  if (providerMode === 'curated') {
    return tryCuratedAssetPool(concept, {
      isoDate,
      publishedLogEntries,
      recentEntries,
      sharpImpl,
      fetchImpl,
      assetPool
    });
  }

  return {
    ok: false,
    skipped: true,
    skipReason: `unsupported_or_disabled_provider:${providerMode}`,
    provider: providerMode
  };
}

export async function generateSocialImage({
  catalogItem,
  isoDate,
  isoHyphen,
  publishedLogEntries = [],
  recentImageEntries = [],
  dryRun = false,
  outDir = null,
  fileNameId = null,
  sharpImpl = null,
  fetchImpl = undefined,
  assetPool = null,
  conceptOverrides = null
} = {}) {
  const started = Date.now();
  const concept = buildImageConcept(catalogItem, {
    isoDate,
    recentEntries: recentImageEntries,
    overrides: conceptOverrides || {}
  });

  const activeProvider = (process.env.SOCIAL_IMAGE_PROVIDER || SOCIAL_IMAGE_PROVIDER || 'openai').toLowerCase();

  logSocialImageEvent('SocialImageGenerationStarted', {
    mode: concept.mode,
    contentId: concept.contentId,
    provider: activeProvider,
    headline: concept.imageHeadline,
    semanticActivity: concept.semanticActivity,
    sport: concept.sport
  });

  const photo = await generatePhotoBuffer(concept, {
    isoDate,
    activity: concept.semanticActivity || catalogItem?.activity,
    publishedLogEntries,
    recentEntries: recentImageEntries,
    sharpImpl,
    fetchImpl,
    assetPool
  });

  if (photo?.skipped) {
    const skipReason = photo.skipReason || 'no_approved_media_available';
    logSocialImageEvent('SocialImageSkipped', {
      mode: concept.mode,
      contentId: concept.contentId,
      reason: skipReason,
      provider: photo.provider || activeProvider
    });
    return {
      ok: false,
      skipped: true,
      skipReason,
      concept,
      provider: photo.provider || activeProvider,
      fallback: false,
      incrementalSpendUsd: 0,
      error: skipReason,
      durationMs: Date.now() - started
    };
  }

  if (!photo?.ok || !photo.buffer?.length) {
    const reason = photo?.error || 'photo_required';
    logSocialImageEvent('SocialImageGenerationFailed', {
      mode: concept.mode,
      contentId: concept.contentId,
      reason,
      provider: photo?.provider || activeProvider
    });
    return {
      ok: false,
      skipped: false,
      concept,
      provider: photo?.provider || activeProvider,
      fallback: false,
      error: `photo_required:${reason}`,
      durationMs: Date.now() - started
    };
  }

  const asset = photo.asset || null;
  if (asset) {
    concept.sport = asset.sport || concept.sport;
    concept.semanticActivity = asset.sport || concept.semanticActivity;
    concept.setting = asset.setting || '';
    concept.framing = asset.framing || '';
    concept.cropPosition = asset.cropPosition || 'attention';
    concept.cropSignature = asset.cropSignature || '';
    concept.assetId = asset.assetId;
    concept.sourceTier = asset.sourceTier;
    concept.stockPhotoId = asset.assetId;
    concept.skipOverlayForBrandedGraphic = Boolean(asset.skipOverlayForBrandedGraphic);
    concept.visualConcept = asset.scene || concept.visualConcept;
    // Keep overlay short and specific to the post & actual activity shown.
    concept.imageHeadline = resolveShortPostHeadline(asset, concept.mode, concept.imageHeadline);
    concept.imageSubheadline = '';
  } else if (photo.provider === 'openai') {
    const meta = resolveOpenAiSceneMeta(concept.mode, isoDate);
    concept.sport = meta.sport;
    concept.semanticActivity = meta.sport;
    concept.imageHeadline = meta.headline;
    concept.visualConcept = photo.prompt || concept.visualConcept;
  } else if (photo.prompt) {
    concept.visualConcept = concept.visualConcept || concept.photoPrompt;
  }

  const composed = await composeSocialImageFromPhoto(photo.buffer, concept, { sharpImpl });
  const fingerprints = await computeImageFingerprints(composed.buffer, { sharpImpl });
  const registry = loadMediaRegistry();
  const creativeId = `${concept.contentId}:${isoDate}`;
  const sourceIds = [asset?.assetId, asset?.sourcePhotoKey, photo.stockPhotoId].filter(Boolean);
  const dupCheck = checkMediaDuplicate({ fingerprints, sourceIds, creativeId, isoDate }, registry);
  if (dupCheck.duplicate) {
    const skipReason = `duplicate_media_blocked:${dupCheck.matchType}:${dupCheck.matchedRecord?.recordId || dupCheck.matchedValue || 'history'}`;
    logSocialImageEvent('SocialImageDuplicateBlocked', {
      mode: concept.mode,
      contentId: concept.contentId,
      matchType: dupCheck.matchType,
      matchedRecordId: dupCheck.matchedRecord?.recordId || null
    });
    return {
      ok: false,
      skipped: true,
      skipReason,
      concept,
      provider: photo.modelId || photo.provider || activeProvider,
      fallback: false,
      fingerprints,
      duplicateMatch: dupCheck,
      error: skipReason,
      durationMs: Date.now() - started
    };
  }

  const uniqueId = fileNameId
    ? `${fileNameId}-${asset?.assetId || photo.modelId?.replace(/[^a-z0-9-]+/gi, '-') || concept.contentId}`
    : `${concept.contentId}-${isoDate}-${crypto.randomBytes(3).toString('hex')}`;
  const key = buildSocialImageKey({ isoHyphen, uniqueId });
  const saved = await saveLocalSocialImage({
    buffer: composed.buffer,
    isoHyphen,
    uniqueId,
    outDir
  });

  const provider = photo.modelId || photo.provider || activeProvider;
  const assetProvenance = asset
    ? {
        selectedAsset: asset,
        assetId: asset.assetId,
        sourcePhotoKey: asset.sourcePhotoKey || '',
        sourceTier: asset.sourceTier,
        assetProvider: asset.provider || '',
        assetSourceUrl: photo.sourceUrl || asset.sourceUrl || '',
        assetPageUrl: asset.sourceUrl || '',
        assetLicense: asset.license || '',
        assetLicenseUrl: asset.licenseUrl || '',
        assetOwner: asset.owner || asset.photographer || '',
        sport: asset.sport || concept.sport || '',
        setting: asset.setting || '',
        framing: asset.framing || '',
        cropPosition: asset.cropPosition || 'center',
        cropSignature: asset.cropSignature || '',
        fingerprints,
        creativeId,
        incrementalSpendUsd: 0
      }
    : {
        selectedAsset: null,
        assetId: '',
        sourcePhotoKey: photo.provider === 'openai' ? `openai:${photo.modelId}:${fingerprints.sha256.slice(0, 12)}` : '',
        sourceTier: photo.provider === 'openai' ? 'openai_gpt_image' : provider === 'bedrock' ? 'ai_opt_in' : 'stock',
        assetProvider: photo.provider || provider,
        modelId: photo.modelId || '',
        openaiQuality: photo.quality || '',
        openaiSize: photo.size || '',
        openaiAttempts: photo.attempts || 1,
        openaiUsage: photo.usage || null,
        monthSpentUsd: photo.monthSpentUsd ?? null,
        monthlyCapUsd: photo.monthlyCapUsd ?? null,
        assetSourceUrl: photo.sourceUrl || '',
        assetPageUrl: '',
        assetLicense: photo.provider === 'openai' ? 'OpenAI API Generated Output (commercial use permitted)' : '',
        assetLicenseUrl: photo.provider === 'openai' ? 'https://openai.com/policies/terms-of-use/' : '',
        assetOwner: photo.provider === 'openai' ? 'GetTrainMate (OpenAI GPT Image)' : '',
        sport: concept.sport || '',
        setting: '',
        framing: '',
        cropPosition: concept.cropPosition || 'center',
        cropSignature: '',
        fingerprints,
        creativeId,
        incrementalSpendUsd: photo.costUsd ?? photo.incrementalSpendUsd ?? 0
      };

  if (dryRun) {
    logSocialImageEvent('SocialImageGenerationSucceeded', {
      mode: concept.mode,
      contentId: concept.contentId,
      provider,
      fallback: Boolean(photo.fallback),
      evergreen: false,
      photoBytes: photo.buffer.length,
      seed: photo.seed || null,
      stockPhotoId: asset?.assetId || photo.stockPhotoId || null,
      assetId: asset?.assetId || null,
      sourceTier: asset?.sourceTier || null,
      semanticActivity: concept.semanticActivity,
      primaryFailure: null
    });
    return {
      ok: true,
      skipped: false,
      concept,
      imageUrl: null,
      localPath: saved.localPath,
      imageKey: key,
      provider,
      fallback: Boolean(photo.fallback),
      ...assetProvenance,
      width: composed.width,
      height: composed.height,
      imageBuffer: composed.buffer,
      durationMs: Date.now() - started
    };
  }

  const uploaded = await uploadAndVerifySocialImageBuffer({ buffer: composed.buffer, key });
  if (!uploaded.ok) {
    return {
      ok: false,
      skipped: false,
      concept,
      localPath: saved.localPath,
      imageKey: key,
      provider,
      fallback: Boolean(photo.fallback),
      ...assetProvenance,
      uploadError: uploaded.error,
      durationMs: Date.now() - started
    };
  }

  logSocialImageEvent('SocialImageUploaded', { key, provider, fallback: Boolean(photo.fallback) });
  logSocialImageEvent('SocialImageGenerationSucceeded', {
    mode: concept.mode,
    contentId: concept.contentId,
    provider,
    fallback: Boolean(photo.fallback),
    evergreen: false,
    photoBytes: photo.buffer.length,
    seed: photo.seed || null,
    stockPhotoId: asset?.assetId || photo.stockPhotoId || null,
    assetId: asset?.assetId || null,
    sourceTier: asset?.sourceTier || null,
    semanticActivity: concept.semanticActivity,
    primaryFailure: null
  });

  return {
    ok: true,
    skipped: false,
    concept,
    imageUrl: uploaded.url,
    imageKey: key,
    bucket: uploaded.bucket,
    provider,
    fallback: Boolean(photo.fallback),
    ...assetProvenance,
    width: composed.width,
    height: composed.height,
    imageBuffer: composed.buffer,
    mediaCheck: uploaded.mediaCheck,
    durationMs: Date.now() - started
  };
}
