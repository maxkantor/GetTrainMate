import React from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { CampaignsPanel } from './CampaignsPanel';
import { InboxPanel } from './InboxPanel';
import { CustomersPanel } from './CustomersPanel';
import { AnalyticsPanel } from './AnalyticsPanel';
import { SettingsPanel } from './SettingsPanel';

const getMock = vi.fn();
const postMock = vi.fn();
const putMock = vi.fn();

vi.mock('@/services/adminApiService', () => ({
  adminApiService: {
    get: (...args: unknown[]) => getMock(...args),
    post: (...args: unknown[]) => postMock(...args),
    put: (...args: unknown[]) => putMock(...args),
  },
}));

vi.mock('./components', async () => {
  const actual = await vi.importActual<typeof import('./components')>('./components');
  return {
    ...actual,
    startDiscoveryJob: vi.fn(),
    pollDiscoveryJob: vi.fn(),
    discoverySummary: () => 'Discovery done',
  };
});

function shared() {
  return {
    onError: vi.fn(),
    onNotice: vi.fn(),
    refreshKey: 0,
    requestRefresh: vi.fn(),
  };
}

describe('Customer Acquisition secondary panels', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('CampaignsPanel lists campaigns and Pause action', async () => {
    getMock.mockResolvedValue([
      {
        campaignId: 'atl',
        displayName: 'Atlanta',
        status: 'active',
        language: 'en',
        country: 'US',
        market: 'Atlanta',
      },
    ]);
    render(<CampaignsPanel {...shared()} />);
    expect(await screen.findAllByText(/Atlanta/i)).not.toHaveLength(0);
    expect(screen.getByRole('button', { name: /^Pause$/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Discover$/i })).toBeInTheDocument();
  });

  it('InboxPanel loads threads and category filters', async () => {
    getMock.mockImplementation(async (url: string) => {
      if (String(url).endsWith('/threads') || String(url).includes('/threads?')) {
        return [{ threadId: 't1', subject: 'Re: partnership', prospectId: 'p1' }];
      }
      if (String(url).includes('/prospects')) {
        return [{ prospectId: 'p1', organizationName: 'Fit Studio' }];
      }
      return [];
    });
    render(<InboxPanel {...shared()} />);
    expect(await screen.findByText('Fit Studio')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^All$/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Needs response/i })).toBeInTheDocument();
  });

  it('CustomersPanel loads acquisition customers', async () => {
    getMock.mockResolvedValue([
      {
        customerId: 'c1',
        organizationName: 'Fit Club',
        email: 'c@fit.test',
        customerStatus: 'PAYING_CUSTOMER',
        entityType: 'ORGANIZATION',
      },
    ]);
    render(<CustomersPanel {...shared()} />);
    expect(await screen.findByText('Fit Club')).toBeInTheDocument();
    expect(screen.getByLabelText('Search')).toBeInTheDocument();
  });

  it('CustomersPanel unwraps { customers } API envelope', async () => {
    getMock.mockResolvedValue({
      count: 1,
      customers: [
        {
          prospectId: 'p1',
          organizationName: 'Atlanta Pickleball Club',
          customerStatus: 'ACTIVATED',
          referralSignups: 1,
          activatedUsers: 1,
        },
      ],
    });
    render(<CustomersPanel {...shared()} />);
    expect(await screen.findByText('Atlanta Pickleball Club')).toBeInTheDocument();
  });

  it('AnalyticsPanel loads dashboard analytics', async () => {
    getMock.mockImplementation(async (url: string) => {
      const u = String(url);
      if (u.includes('/acquisition/dashboard')) {
        return {
          northStars: { newSignups: 1, activatedUsers: 0, payingCustomers: 0, revenueCents: 0 },
          funnel: { discovered: 5, sent: 2 },
        };
      }
      if (u.includes('/metrics')) return {};
      if (u.includes('/prospects')) return [];
      if (u.includes('/campaigns')) return [];
      return {};
    });
    render(<AnalyticsPanel {...shared()} />);
    await waitFor(() => {
      expect(getMock).toHaveBeenCalled();
    });
    expect(await screen.findByText('New signups')).toBeInTheDocument();
  });

  it('AnalyticsPanel shows the real Delivered count when SES tracking is configured', async () => {
    getMock.mockImplementation(async (url: string) => {
      const u = String(url);
      if (u.includes('/acquisition/dashboard')) {
        return {
          northStars: { newSignups: 1, activatedUsers: 0, payingCustomers: 0, revenueCents: 0 },
          funnel: { discovered: 5, sent: 2 },
        };
      }
      if (u.includes('/metrics')) return { sent: 10, delivered: 7, bounced: 1 };
      if (u.includes('/settings')) return { deliveredTracking: 'CONFIGURED' };
      if (u.includes('/prospects')) return [];
      if (u.includes('/campaigns')) return [];
      return {};
    });
    render(<AnalyticsPanel {...shared()} />);
    expect(await screen.findByText('Delivered')).toBeInTheDocument();
    // The delivered count (7) must render instead of the old hardcoded placeholder.
    expect(await screen.findByText('7')).toBeInTheDocument();
    expect(screen.queryByText('NOT TRACKED')).not.toBeInTheDocument();
  });

  it('SettingsPanel loads and can save', async () => {
    getMock.mockResolvedValue({
      dailyLimit: 10,
      pauseAllOutreach: false,
      testRecipientsOnly: true,
      testRecipients: ['a@test.com'],
      prospectsPerRun: 8,
      researchContactsPerRun: 10,
      draftsPerRun: 5,
    });
    putMock.mockResolvedValue({
      dailyLimit: 10,
      pauseAllOutreach: false,
      testRecipientsOnly: true,
      testRecipients: ['a@test.com'],
      prospectsPerRun: 8,
      researchContactsPerRun: 10,
      draftsPerRun: 5,
    });
    const props = shared();
    render(<SettingsPanel {...props} />);
    expect(await screen.findByText(/Outreach controls/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Save settings/i }));
    await waitFor(() => {
      expect(putMock).toHaveBeenCalled();
    });
    expect(props.onNotice).toHaveBeenCalledWith('Settings saved');
  });

  it('SettingsPanel shows bounce-health value, threshold, and acknowledge', async () => {
    getMock.mockResolvedValue({
      dailyLimit: 10,
      pauseAllOutreach: false,
      bounceHealth: {
        status: 'paused',
        window: 'last_50_sends',
        sampleSends: 50,
        sampleBounces: 7,
        ratePct: 14,
        thresholdPct: 8,
        minSample: 20,
        rateUnsafe: true,
        unsafePause: true,
        lifetimeBounceCount: 9,
        lifetimeSentCount: 112,
        lifetimeRatePct: 8.04,
        queueBouncedCount: 11,
        clearHint: 'Pause clears when the windowed bounce rate drops to 8% or below, or when you acknowledge this window.',
      },
    });
    putMock.mockResolvedValue({
      dailyLimit: 10,
      pauseAllOutreach: false,
      bounceHealth: { status: 'acknowledged', rateUnsafe: true, sampleSends: 50, sampleBounces: 7, ratePct: 14, thresholdPct: 8 },
    });
    const props = shared();
    render(<SettingsPanel {...props} />);
    expect(await screen.findByText(/Bounce health: PAUSED/i)).toBeInTheDocument();
    expect(screen.getByText(/7 \/ 50 bounced \(14%\)/i)).toBeInTheDocument();
    expect(screen.getByText(/threshold 8%/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Acknowledge bounce health/i }));
    await waitFor(() => {
      expect(putMock).toHaveBeenCalledWith(
        expect.stringMatching(/\/settings/),
        expect.objectContaining({ acknowledgeBounceHealth: true }),
      );
    });
  });
});
