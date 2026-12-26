import React from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { ApprovalsPanel } from './ApprovalsPanel';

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

const draft = {
  queueId: 'q1',
  prospectId: 'p1',
  organizationName: 'Body Awareness Studio',
  recipient: 'hello@body.example',
  subject: 'Help members find partners',
  bodyText: 'Hi there',
  status: 'draft',
  followUpNumber: 0,
};

function props() {
  return {
    onError: vi.fn(),
    onNotice: vi.fn(),
    refreshKey: 0,
    requestRefresh: vi.fn(),
  };
}

describe('ApprovalsPanel — tabs and send controls', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    getMock.mockImplementation(async (url: string) => {
      const u = String(url);
      if (u.includes('/settings')) return { dailyLimit: 10, pauseAllOutreach: false };
      if (u.includes('/acquisition/dashboard')) return { settings: { dailyLimit: 10, sentToday: 1 } };
      if (u.includes('/queue')) return [draft];
      return {};
    });
    postMock.mockImplementation(async (url: string) => {
      if (String(url).includes('/dedupe')) return { readyDraftsRetired: 0 };
      return {};
    });
  });

  it('renders Ready / Sent / Held tabs and SEND control', async () => {
    render(<ApprovalsPanel {...props()} />);
    await screen.findByText('Body Awareness Studio');
    expect(screen.getByRole('button', { name: /Ready — Auto \(1\)/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Sent \(/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Held \(/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^SEND 1$/i })).toBeInTheDocument();
  });

  it('opens confirm dialog when SEND is clicked', async () => {
    render(<ApprovalsPanel {...props()} />);
    await screen.findByText('Body Awareness Studio');
    fireEvent.click(screen.getByRole('button', { name: /^SEND 1$/i }));
    expect(await screen.findByText(/Send 1 email/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /SEND NOW/i })).toBeInTheDocument();
  });

  it('row Send posts approve-and-send and shows sticky result (not wiped by reload)', async () => {
    postMock.mockImplementation(async (url: string) => {
      if (String(url).includes('/dedupe')) return { readyDraftsRetired: 0 };
      if (String(url).includes('/approve-and-send')) return { sent: true };
      return {};
    });
    render(<ApprovalsPanel {...props()} />);
    await screen.findByText('Body Awareness Studio');
    fireEvent.click(screen.getByRole('button', { name: /^Send$/i }));

    await waitFor(() => {
      expect(postMock).toHaveBeenCalledWith(
        expect.stringMatching(/queue\/q1\/approve-and-send/),
        expect.objectContaining({ confirm: true }),
      );
    });

    await waitFor(() => {
      expect(screen.getByText('Sent')).toBeInTheDocument();
    });
  });

  it('manual send warns and requires confirm when bounce health is unsafe', async () => {
    postMock.mockImplementation(async (url: string, body?: { confirmBounceHealth?: boolean }) => {
      if (String(url).includes('/dedupe')) return { readyDraftsRetired: 0 };
      if (String(url).includes('/approve-and-send')) {
        if (body?.confirmBounceHealth) return { sent: true };
        return {
          sent: false,
          needsBounceConfirm: true,
          error: 'bounce_health_confirm_required',
          bounceHealth: { sampleBounces: 7, sampleSends: 50, ratePct: 14, thresholdPct: 8, window: 'last_50_sends' },
        };
      }
      return {};
    });
    render(<ApprovalsPanel {...props()} />);
    await screen.findByText('Body Awareness Studio');
    fireEvent.click(screen.getByRole('button', { name: /^Send$/i }));
    expect(await screen.findByText(/Bounce health warning/i)).toBeInTheDocument();
    expect(screen.getByText(/7 \/ 50 bounced/i)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Confirm & send/i }));
    await waitFor(() => {
      expect(postMock).toHaveBeenCalledWith(
        expect.stringMatching(/queue\/q1\/approve-and-send/),
        expect.objectContaining({ confirm: true, confirmBounceHealth: true }),
      );
    });
  });
});

describe('ApprovalsPanel — failure label breakdown', () => {
  const row = (queueId: string, status: string, extra: Record<string, unknown> = {}) => ({
    queueId,
    prospectId: `p-${queueId}`,
    organizationName: `Org ${queueId}`,
    recipient: `${queueId}@example.com`,
    subject: 'Hello',
    bodyText: 'Body',
    status,
    followUpNumber: 0,
    ...extra,
  });

  const queue = [
    row('f1', 'failed', { lastError: 'ses_rejected' }),
    row('f2', 'failed'),
    row('b1', 'bounced'),
    row('o1', 'opted_out'),
    row('r1', 'rejected'),
    row('s1', 'suppressed'),
    row('sch1', 'scheduled', { followUpNumber: 1 }),
  ];

  beforeEach(() => {
    vi.clearAllMocks();
    getMock.mockImplementation(async (url: string) => {
      const u = String(url);
      if (u.includes('/settings')) return { dailyLimit: 10, pauseAllOutreach: false };
      if (u.includes('/acquisition/dashboard')) return { settings: { dailyLimit: 10, sentToday: 0 } };
      if (u.includes('/queue')) return queue;
      return {};
    });
  });

  it('splits Failed into per-status counts instead of one lump', async () => {
    render(<ApprovalsPanel {...props()} />);
    expect(
      await screen.findByText(/Failed 2 · Bounced 1 · Opted out 1 · Rejected 1 · Suppressed 1/),
    ).toBeInTheDocument();
    expect(screen.queryByText(/Ineligible/)).not.toBeInTheDocument();
    // Total held count still includes every row — nothing is dropped.
    expect(screen.getByRole('button', { name: /Held \(7\)/i })).toBeInTheDocument();
  });

  it('groups the Held tab by status and keeps every row', async () => {
    render(<ApprovalsPanel {...props()} />);
    fireEvent.click(await screen.findByRole('button', { name: /Held \(7\)/i }));
    expect(await screen.findByText(/Scheduled follow-ups \(1\)/i)).toBeInTheDocument();
    expect(screen.getByText(/^Failed \(2\)$/i)).toBeInTheDocument();
    expect(screen.getByText(/^Bounced \(1\)$/i)).toBeInTheDocument();
    expect(screen.getByText(/^Opted out \(1\)$/i)).toBeInTheDocument();
    expect(screen.getByText(/^Rejected \(1\)$/i)).toBeInTheDocument();
    expect(screen.getByText(/^Suppressed \(1\)$/i)).toBeInTheDocument();
    for (const id of ['f1', 'f2', 'b1', 'o1', 'r1', 's1', 'sch1']) {
      expect(screen.getByText(`Org ${id}`)).toBeInTheDocument();
    }
    expect(screen.getByText(/Failed — ses_rejected/)).toBeInTheDocument();
  });

  it('shows Ineligible only when such rows exist', async () => {
    getMock.mockImplementation(async (url: string) => {
      const u = String(url);
      if (u.includes('/settings')) return { dailyLimit: 10, pauseAllOutreach: false };
      if (u.includes('/acquisition/dashboard')) return { settings: { dailyLimit: 10, sentToday: 0 } };
      if (u.includes('/queue')) return [row('i1', 'ineligible'), row('f1', 'failed')];
      return {};
    });
    render(<ApprovalsPanel {...props()} />);
    expect(await screen.findByText(/Failed 1 .* Ineligible 1/)).toBeInTheDocument();
  });
});
