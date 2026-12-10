import test from 'node:test';
import assert from 'node:assert/strict';
import {
  ASSET_POOL_PATH,
  SOURCING_ORDER,
  assessAssetCategoryFit,
  assertCaptionDoesNotImplyPicturedUsers,
  buildCaptionForSelectedAsset,
  computeCropSignature,
  loadAssetPool,
  resolveShortPostHeadline,
  selectSourcedAsset,
  validateAssetRecord
} from '../lib/social-asset-pool.mjs';
import { CATALOG, resolveOwnedSocialCreative } from '../lib/owned-social-catalog.mjs';

test('asset-pool.json loads with visually verified, rights-cleared assets for TRAIN, VIBE, and DATE', () => {
  const pool = loadAssetPool(ASSET_POOL_PATH);
  assert.deepEqual(pool.sourcingOrder, SOURCING_ORDER);
  assert.ok(pool.verified_free_stock.length >= 4);
  assert.ok(pool.approved_fallback.length >= 1);

  for (const mode of ['TRAIN', 'VIBE', 'DATE']) {
    assert.ok(
      pool.verified_free_stock.some((a) => a.modes.includes(mode)),
      `Missing visually verified stock for ${mode}`
    );
  }

  for (const tier of SOURCING_ORDER) {
    for (const asset of pool[tier]) {
      assert.deepEqual(validateAssetRecord(asset), [], `Invalid asset ${asset.assetId}`);
    }
  }
});

test('category visual rules reject solo TRAIN, <3 VIBE, and headless/wedding DATE crops', () => {
  assert.equal(
    assessAssetCategoryFit(
      {
        sourceTier: 'verified_free_stock',
        visuallyVerifiedCrop: true,
        activityVisible: true,
        facesClear: true,
        subjectCount: 1,
        scene: 'solo tennis player serving'
      },
      'TRAIN'
    ).ok,
    false
  );
  assert.equal(
    assessAssetCategoryFit(
      {
        sourceTier: 'verified_free_stock',
        visuallyVerifiedCrop: true,
        activityVisible: true,
        facesClear: true,
        subjectCount: 2,
        scene: 'two friends talking'
      },
      'VIBE'
    ).ok,
    false
  );
  assert.equal(
    assessAssetCategoryFit(
      {
        sourceTier: 'verified_free_stock',
        visuallyVerifiedCrop: true,
        activityVisible: true,
        facesClear: false,
        subjectCount: 2,
        scene: 'couple holding hands headless crop'
      },
      'DATE'
    ).ok,
    false
  );
});

test('strict sourcing order: owned -> verified_free_stock -> approved_fallback -> skip', () => {
  const pool = {
    owned: [
      {
        assetId: 'owned-1',
        sourceTier: 'owned',
        localPath: 'apps/web/public/images/og-image.jpg',
        sourceUrl: 'repo://apps/web/public/images/og-image.jpg',
        sourcePhotoKey: 'local:owned-1',
        owner: 'GetTrainMate',
        license: 'Owned by GetTrainMate',
        approved: true,
        visuallyVerifiedCrop: true,
        subjectCount: 2,
        activityVisible: true,
        facesClear: true,
        modes: ['TRAIN'],
        sport: 'gym',
        setting: 'gym',
        framing: 'medium',
        cropPosition: 'center',
        scene: 'two adults spotting each other in a gym'
      }
    ],
    verified_free_stock: [
      {
        assetId: 'stock-1',
        sourceTier: 'verified_free_stock',
        provider: 'unsplash',
        unsplashId: 'photo-1571019614242-c5c5dee9f50b',
        sourcePhotoKey: 'unsplash:photo-1571019614242-c5c5dee9f50b',
        sourceUrl: 'https://unsplash.com/photos/c5c5dee9f50b',
        imageUrl: 'https://images.unsplash.com/photo-1571019614242-c5c5dee9f50b?w=1080&h=1350&fit=crop&q=85',
        license: 'Unsplash License (free for commercial use)',
        approved: true,
        visuallyVerifiedCrop: true,
        subjectCount: 2,
        activityVisible: true,
        facesClear: true,
        modes: ['TRAIN'],
        sport: 'gym',
        setting: 'gym',
        framing: 'medium',
        cropPosition: 'center',
        scene: 'two adults training together on a gym floor'
      }
    ],
    approved_fallback: [
      {
        assetId: 'fallback-1',
        sourceTier: 'approved_fallback',
        provider: 'gettrainmate_brand',
        localPath: 'apps/web/public/images/og-image.jpg',
        sourceUrl: 'repo://apps/web/public/images/og-image.jpg',
        owner: 'GetTrainMate',
        license: 'Owned by GetTrainMate',
        approved: true,
        visuallyVerifiedCrop: true,
        modes: ['TRAIN'],
        sport: 'branded_graphic',
        setting: 'brand-card',
        framing: 'branded-card',
        cropPosition: 'center'
      }
    ]
  };

  const r1 = selectSourcedAsset({ mode: 'TRAIN', isoDate: '2026-12-09', pool });
  assert.equal(r1.ok, true);
  assert.equal(r1.asset.assetId, 'owned-1');

  const r2 = selectSourcedAsset({
    mode: 'TRAIN',
    isoDate: '2026-12-10',
    publishedLogEntries: [{ status: 'published', assetId: 'owned-1' }],
    pool
  });
  assert.equal(r2.ok, true);
  assert.equal(r2.asset.assetId, 'stock-1');

  // Alternate crop of the same sourcePhotoKey must be rejected and fall through to fallback
  const altCropPool = {
    ...pool,
    verified_free_stock: [
      {
        ...pool.verified_free_stock[0],
        assetId: 'stock-1-alt-crop',
        cropPosition: 'west'
      }
    ]
  };
  const r3 = selectSourcedAsset({
    mode: 'TRAIN',
    isoDate: '2026-12-11',
    publishedLogEntries: [
      { status: 'published', assetId: 'owned-1' },
      { status: 'published', assetId: 'stock-1', sourcePhotoKey: 'unsplash:photo-1571019614242-c5c5dee9f50b' }
    ],
    pool: altCropPool
  });
  assert.equal(r3.ok, true);
  assert.equal(r3.asset.assetId, 'fallback-1');

  // No approved fallback => skip with explicit reason
  const r4 = selectSourcedAsset({
    mode: 'TRAIN',
    isoDate: '2026-12-12',
    publishedLogEntries: [
      { status: 'published', assetId: 'owned-1' },
      { status: 'published', assetId: 'stock-1', sourcePhotoKey: 'unsplash:photo-1571019614242-c5c5dee9f50b' }
    ],
    pool: { ...altCropPool, approved_fallback: [] }
  });
  assert.equal(r4.ok, false);
  assert.equal(r4.skipped, true);
  assert.match(r4.reason, /no_approved_media_available:TRAIN/);
});

test('captions written after asset selection match activity and never imply pictured users are matches', () => {
  const pool = loadAssetPool(ASSET_POOL_PATH);
  for (const asset of pool.verified_free_stock) {
    for (const mode of asset.modes) {
      const headline = resolveShortPostHeadline(asset, mode);
      assert.ok(headline.length > 0 && headline.length <= 50, `${asset.assetId} ${mode}: ${headline}`);
      const caption = buildCaptionForSelectedAsset(asset, { mode, language: 'en' });
      assert.equal(assertCaptionDoesNotImplyPicturedUsers(caption).ok, true, asset.assetId);
      assert.match(caption, /No guaranteed matches/i);
    }
  }
  for (const item of CATALOG) {
    const creative = resolveOwnedSocialCreative(item, { isoDate: '2026-12-09' });
    assert.equal(assertCaptionDoesNotImplyPicturedUsers(creative.facebook).ok, true, item.contentId);
  }
  assert.equal(
    assertCaptionDoesNotImplyPicturedUsers('This couple matched on GetTrainMate last week!').ok,
    false
  );
  assert.ok(computeCropSignature(pool.verified_free_stock[0]).includes(':'));
});
