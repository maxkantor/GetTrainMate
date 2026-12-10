import { readPublishedLog } from './owned-social-log.mjs';

export function recentImageEntries(log, { days = 30, now = Date.now() } = {}) {
  const cutoff = now - days * 24 * 60 * 60 * 1000;
  return (log.entries || [])
    .filter((e) => Date.parse(e.publishedAtUtc || e.generatedAtUtc || 0) >= cutoff)
    .map((e) => ({
      status: e.status || '',
      publishedAtUtc: e.publishedAtUtc || '',
      contentId: e.contentId,
      imageHeadline: e.imageHeadline || '',
      visualConcept: e.visualConcept || e.photoPrompt || '',
      photoPrompt: e.photoPrompt || e.visualConcept || '',
      cta: e.imageCta || e.cta || '',
      headlineVariant: e.headline_variant || e.headlineVariant || '',
      ctaVariant: e.cta_variant || e.ctaVariant || '',
      copyVariant: e.copy_variant || e.copyVariant || '',
      colorTreatment: e.colorTreatment || '',
      imageKey: e.imageKey || '',
      imageUrl: e.imageUrl || '',
      imageProvider: e.imageProvider || '',
      imageFallback: Boolean(e.imageFallback),
      imageSeed: e.imageSeed ?? null,
      stockPhotoId: e.stockPhotoId || '',
      assetId: e.assetId || '',
      sourcePhotoKey: e.sourcePhotoKey || '',
      sourceTier: e.sourceTier || '',
      assetLicense: e.assetLicense || '',
      sport: e.sport || e.semanticActivity || '',
      setting: e.setting || '',
      framing: e.framing || '',
      cropPosition: e.cropPosition || '',
      cropSignature: e.cropSignature || '',
      stage: e.stage || '',
      category: e.category || '',
      semanticActivity: e.semanticActivity || e.sport || '',
      standardVersion: e.standardVersion || '',
      mode: e.mode || '',
      language: e.language || e.locale || ''
    }))
    .filter((e) => e.imageHeadline || e.visualConcept || e.photoPrompt);
}

export function loadRecentImageHistory({ days = 30 } = {}) {
  return recentImageEntries(readPublishedLog(), { days });
}
