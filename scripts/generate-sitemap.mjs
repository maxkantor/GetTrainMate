#!/usr/bin/env node
/**
 * Regenerate apps/web/public/sitemap.xml.
 * World Cup URLs are included only when WORLD_CUP_SEO is explicitly enabled (default false).
 * Uses honest per-route lastmod from git history instead of stamping build date on every URL.
 * Run: node scripts/generate-sitemap.mjs
 */
import { execFileSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { isWorldCupSeoEnabled } from './worldCupSeo.mjs';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const OUT = join(ROOT, 'apps/web/public/sitemap.xml');
const ORIGIN = 'https://gettrainmate.com';

const WC_TEAMS = [
  'mexico', 'south-africa', 'south-korea', 'czechia', 'canada', 'bosnia-herzegovina', 'qatar', 'switzerland',
  'brazil', 'morocco', 'haiti', 'scotland', 'usa', 'paraguay', 'australia', 'turkiye',
  'germany', 'curacao', 'ivory-coast', 'ecuador', 'netherlands', 'japan', 'sweden', 'tunisia',
  'belgium', 'egypt', 'iran', 'new-zealand', 'spain', 'cape-verde', 'saudi-arabia', 'uruguay',
  'france', 'senegal', 'norway', 'iraq', 'argentina', 'algeria', 'austria', 'jordan',
  'portugal', 'colombia', 'dr-congo', 'uzbekistan', 'england', 'croatia', 'ghana', 'panama',
];

function gitLastMod(relPath, fallback) {
  if (!relPath) return fallback;
  try {
    const out = execFileSync('git', ['log', '-1', '--format=%cs', '--', relPath], {
      cwd: ROOT,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
    }).trim();
    if (/^\d{4}-\d{2}-\d{2}$/.test(out)) return out;
  } catch {
    // Fallback when git history is unavailable (e.g., shallow build container)
  }
  return fallback;
}

/** Core live, indexable, canonical URLs. */
const STATIC = [
  { loc: '/', changefreq: 'weekly', priority: '1.0', source: 'apps/web/src/pages/Landing.tsx', fallbackLastmod: '2026-12-09' },
  { loc: '/signup', changefreq: 'monthly', priority: '0.9', source: 'apps/web/src/pages/Signup.tsx', fallbackLastmod: '2026-12-09' },
  { loc: '/pricing', changefreq: 'monthly', priority: '0.9', source: 'apps/web/src/pages/Pricing.tsx', fallbackLastmod: '2026-10-15' },
  { loc: '/about', changefreq: 'monthly', priority: '0.8', source: 'apps/web/src/pages/About.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/workout-partner', changefreq: 'weekly', priority: '0.9', source: 'apps/web/src/pages/ModeLandingPage.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/meet-people', changefreq: 'weekly', priority: '0.9', source: 'apps/web/src/pages/ModeLandingPage.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/active-dating', changefreq: 'weekly', priority: '0.9', source: 'apps/web/src/pages/ModeLandingPage.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/atlanta-training-partners', changefreq: 'weekly', priority: '0.8', source: 'apps/web/src/pages/AtlantaTrainingPartners.tsx', fallbackLastmod: '2026-12-10' },
  { loc: '/san-francisco', changefreq: 'weekly', priority: '0.9', source: 'apps/web/src/pages/SanFranciscoLanding.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/go', changefreq: 'weekly', priority: '0.85', source: 'apps/web/src/pages/GoLanding.tsx', fallbackLastmod: '2026-09-18' },
  // Canonical partner hub only — legacy /partners/atlanta* 301 → /partners/us/atlanta*
  { loc: '/partners/us/atlanta', changefreq: 'weekly', priority: '0.85', source: 'apps/web/src/pages/PartnerHubPage.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/partners/us/atlanta/atl-track-club', changefreq: 'weekly', priority: '0.8', source: 'apps/web/src/data/atlantaPartners.ts', fallbackLastmod: '2026-09-18' },
  { loc: '/partners/us/atlanta/atl-f3', changefreq: 'weekly', priority: '0.8', source: 'apps/web/src/data/atlantaPartners.ts', fallbackLastmod: '2026-09-18' },
  { loc: '/invite', changefreq: 'weekly', priority: '0.85', source: 'apps/web/src/pages/InvitePage.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/faq', changefreq: 'monthly', priority: '0.8', source: 'apps/web/src/pages/FAQ.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/contact', changefreq: 'monthly', priority: '0.8', source: 'apps/web/src/pages/Contact.tsx', fallbackLastmod: '2026-11-15' },
  { loc: '/gear', changefreq: 'monthly', priority: '0.7', source: 'apps/web/src/pages/Gear.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/platform', changefreq: 'monthly', priority: '0.7', source: 'apps/web/src/pages/Platform.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/privacy', changefreq: 'yearly', priority: '0.5', source: 'apps/web/src/pages/Privacy.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/terms', changefreq: 'yearly', priority: '0.5', source: 'apps/web/src/pages/Terms.tsx', fallbackLastmod: '2026-09-18' },
];

const WORLD_CUP_STATIC = [
  { loc: '/world-cup', changefreq: 'daily', priority: '0.95', source: 'apps/web/src/pages/EventHubPage.tsx', fallbackLastmod: '2026-09-18' },
  { loc: '/events/world-cup-2026', changefreq: 'daily', priority: '0.9', source: 'apps/web/src/pages/EventLandingPage.tsx', fallbackLastmod: '2026-09-18' },
];

const includeWorldCup = isWorldCupSeoEnabled();
const teamUrls = includeWorldCup
  ? WC_TEAMS.map((id) => ({
      loc: `/world-cup/team/${id}`,
      changefreq: 'weekly',
      priority: '0.85',
      source: 'apps/web/src/config/wcTeams.ts',
      fallbackLastmod: '2026-09-18',
    }))
  : [];

const urls = [
  ...STATIC,
  ...(includeWorldCup ? WORLD_CUP_STATIC : []),
  ...teamUrls,
];

const xml = `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
${urls.map((u) => `  <url>
    <loc>${ORIGIN}${u.loc}</loc>
    <lastmod>${gitLastMod(u.source, u.fallbackLastmod)}</lastmod>
    <changefreq>${u.changefreq}</changefreq>
    <priority>${u.priority}</priority>
  </url>`).join('\n')}
</urlset>
`;

writeFileSync(OUT, xml, 'utf8');
console.log(
  `Wrote ${urls.length} URLs → ${OUT}`
  + (includeWorldCup ? ' (includes World Cup)' : ' (World Cup omitted — WORLD_CUP_SEO=false)'),
);
