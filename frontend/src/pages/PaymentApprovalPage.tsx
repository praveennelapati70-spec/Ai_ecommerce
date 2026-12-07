import React, { useState, useEffect } from 'react';
import { useParams, useNavigate, Link } from 'react-router-dom';
import {
  Shield,
  CheckCircle,
  XCircle,
  AlertTriangle,
  CreditCard,
  Lock,
  Info,
  Clock,
  Activity,
  ArrowLeft,
} from 'lucide-react';
import { paymentService } from '../services/paymentService';
import type { PaymentIntent, RazorpayOrder } from '../types';

export const PaymentApprovalPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();

  const [intent, setIntent] = useState<PaymentIntent | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);

  // Approval & Checkout State
  const [approving, setApproving] = useState<boolean>(false);
  const [rejecting, setRejecting] = useState<boolean>(false);
  const [rejectReason, setRejectReason] = useState<string>('Unacceptable payment velocity or price');
  const [showRejectModal, setShowRejectModal] = useState<boolean>(false);

  // Razorpay Test Checkout Modal State
  const [activeRazorpayOrder, setActiveRazorpayOrder] = useState<RazorpayOrder | null>(null);
  const [isProcessingCheckout, setIsProcessingCheckout] = useState<boolean>(false);
  const [paymentSuccessData, setPaymentSuccessData] = useState<any>(null);

  useEffect(() => {
    if (id) {
      loadIntent(Number(id));
    }
  }, [id]);

  const loadIntent = async (intentId: number) => {
    setLoading(true);
    setError(null);
    try {
      const data = await paymentService.getPaymentIntent(intentId);
      setIntent(data);
    } catch (err: any) {
      setError(err?.response?.data?.detail || err?.message || 'Failed to load payment intent');
    } finally {
      setLoading(false);
    }
  };

  const handleApproveAndPay = async () => {
    if (!intent) return;
    setApproving(true);
    setError(null);
    try {
      const rzpOrder = await paymentService.approvePayment(
        intent.id,
        'Merchant Owner / User',
        'Explicit authorization from Payment Approval Gate'
      );
      setActiveRazorpayOrder(rzpOrder);
      await loadIntent(intent.id);
    } catch (err: any) {
      setError(err?.response?.data?.detail || err?.message || 'Payment approval failed');
    } finally {
      setApproving(false);
    }
  };

  const handleReject = async () => {
    if (!intent) return;
    setRejecting(true);
    setError(null);
    try {
      const rejectedIntent = await paymentService.rejectPayment(
        intent.id,
        'Merchant Owner / User',
        rejectReason
      );
      setIntent(rejectedIntent);
      setShowRejectModal(false);
    } catch (err: any) {
      setError(err?.response?.data?.detail || err?.message || 'Payment rejection failed');
    } finally {
      setRejecting(false);
    }
  };

  const handleSimulateSuccessfulPayment = async () => {
    if (!activeRazorpayOrder || !intent) return;
    setIsProcessingCheckout(true);
    try {
      const mockPaymentId = `pay_test_${Math.random().toString(36).substring(2, 10)}`;
      const verifyRes = await paymentService.verifyPayment({
        payment_intent_id: intent.id,
        razorpay_order_id: activeRazorpayOrder.razorpay_order_id,
        razorpay_payment_id: mockPaymentId,
        razorpay_signature: 'mock_test_signature_valid',
      });
      setPaymentSuccessData(verifyRes);
      setActiveRazorpayOrder(null);
      await loadIntent(intent.id);
    } catch (err: any) {
      setError(err?.response?.data?.detail || err?.message || 'Verification failed');
    } finally {
      setIsProcessingCheckout(false);
    }
  };

  const handleSimulateBankDecline = async () => {
    if (!activeRazorpayOrder || !intent) return;
    setIsProcessingCheckout(true);
    try {
      await paymentService.simulateFailure((activeRazorpayOrder as any).payment_id ?? intent.id, 'Simulated Card Declined (Test Mode)');
      setActiveRazorpayOrder(null);
      await loadIntent(intent.id);
    } catch (err: any) {
      setError(err?.response?.data?.detail || err?.message || 'Failure simulation error');
    } finally {
      setIsProcessingCheckout(false);
    }
  };

  const renderRiskBadge = (level: string) => {
    const palette: Record<string, { bg: string; color: string; border: string; label: string }> = {
      LOW: {
        bg: '#DCFCE7',
        color: '#15803D',
        border: '#86EFAC',
        label: 'Risk: LOW (≤25% limit)',
      },
      MEDIUM: {
        bg: '#FEF3C7',
        color: '#B45309',
        border: '#FDE68A',
        label: 'Risk: MEDIUM (25%–75% limit)',
      },
      HIGH: {
        bg: '#FFEDD5',
        color: '#C2410C',
        border: '#FDBA74',
        label: 'Risk: HIGH (>75% limit)',
      },
      BLOCKED: {
        bg: '#FEE2E2',
        color: '#B91C1C',
        border: '#FCA5A5',
        label: 'Risk: BLOCKED (Exceeds Policy)',
      },
    };
    const style = palette[level];
    if (!style) return null;
    return (
      <span
        style={{
          display: 'inline-flex',
          alignItems: 'center',
          gap: '6px',
          padding: '5px 12px',
          borderRadius: '999px',
          fontSize: '0.75rem',
          fontWeight: 700,
          background: style.bg,
          color: style.color,
          border: `1px solid ${style.border}`,
        }}
      >
        {level === 'LOW' ? <CheckCircle size={13} /> : level === 'BLOCKED' ? <XCircle size={13} /> : <AlertTriangle size={13} />}
        {style.label}
      </span>
    );
  };

  const renderStatusBadge = (status: string) => {
    const palette: Record<string, { bg: string; color: string; border: string; label: string }> = {
      PENDING_APPROVAL: {
        bg: '#FEF3C7',
        color: '#B45309',
        border: '#FDE68A',
        label: 'Awaiting Human Approval',
      },
      APPROVED: {
        bg: '#DBEAFE',
        color: '#1D4ED8',
        border: '#93C5FD',
        label: 'Approved & Checkout Created',
      },
      COMPLETED: {
        bg: '#DCFCE7',
        color: '#15803D',
        border: '#86EFAC',
        label: 'Payment Captured (PAID)',
      },
      REJECTED: {
        bg: '#FEE2E2',
        color: '#B91C1C',
        border: '#FCA5A5',
        label: 'Rejected by Merchant',
      },
      FAILED: {
        bg: '#FFE4E6',
        color: '#BE123C',
        border: '#FDA4AF',
        label: 'Payment Failed',
      },
    };
    const style = palette[status];
    if (!style) return null;
    return (
      <span
        style={{
          display: 'inline-flex',
          alignItems: 'center',
          gap: '6px',
          padding: '5px 12px',
          borderRadius: '999px',
          fontSize: '0.75rem',
          fontWeight: 700,
          background: style.bg,
          color: style.color,
          border: `1px solid ${style.border}`,
        }}
      >
        {status === 'PENDING_APPROVAL' ? <Clock size={13} /> : status === 'REJECTED' || status === 'FAILED' ? <XCircle size={13} /> : <CheckCircle size={13} />}
        {style.label}
      </span>
    );
  };

  if (loading) {
    return (
      <div
        className="glass-card"
        style={{
          padding: '60px 24px',
          textAlign: 'center',
          maxWidth: '640px',
          margin: '40px auto',
          background: '#FFFFFF',
          border: '1px solid var(--border-subtle)',
        }}
      >
        <Activity size={36} color="#6366F1" className="spinning" style={{ margin: '0 auto 12px' }} />
        <p style={{ color: 'var(--text-muted)', fontSize: '0.9rem' }}>
          Evaluating payment safety bounds...
        </p>
      </div>
    );
  }

  if (error || !intent) {
    return (
      <div
        className="glass-card"
        style={{
          maxWidth: '640px',
          margin: '32px auto',
          padding: '32px',
          textAlign: 'center',
          background: '#FEF2F2',
          border: '1px solid #FECACA',
          display: 'flex',
          flexDirection: 'column',
          alignItems: 'center',
          gap: '14px',
        }}
      >
        <AlertTriangle size={40} color="#DC2626" />
        <h2 style={{ fontSize: '1.25rem', fontWeight: 700, color: '#991B1B' }}>
          Payment Proposal Error
        </h2>
        <p style={{ fontSize: '0.875rem', color: '#7F1D1D' }}>
          {error || 'Payment intent could not be loaded.'}
        </p>
        <button
          type="button"
          className="btn btn-secondary"
          onClick={() => navigate('/ai-buyer')}
          style={{ gap: '6px' }}
        >
          <ArrowLeft size={15} /> Return to AI Buyer Simulator
        </button>
      </div>
    );
  }

  return (
    <div style={{ maxWidth: '1080px', margin: '0 auto', display: 'flex', flexDirection: 'column', gap: '20px', paddingBottom: '32px' }}>
      {/* Header Banner */}
      <div
        className="glass-card"
        style={{
          padding: '22px 24px',
          background: '#FFFFFF',
          border: '1px solid var(--border-subtle)',
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: '16px',
        }}
      >
        <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
            <Link
              to="/ai-buyer"
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                gap: '4px',
                fontSize: '0.75rem',
                fontWeight: 600,
                color: 'var(--text-muted)',
                textDecoration: 'none',
              }}
            >
              <ArrowLeft size={14} /> AI Buyer
            </Link>
            <span
              style={{
                padding: '3px 10px',
                borderRadius: '999px',
                fontSize: '0.7rem',
                fontWeight: 700,
                background: '#EEF2FF',
                color: '#4338CA',
                border: '1px solid #C7D2FE',
              }}
            >
              Razorpay Test Mode
            </span>
            <span
              style={{
                padding: '3px 10px',
                borderRadius: '999px',
                fontSize: '0.7rem',
                fontWeight: 700,
                background: '#ECFDF5',
                color: '#047857',
                border: '1px solid #A7F3D0',
              }}
            >
              Zero Production Money Movement
            </span>
          </div>

          <h1 style={{ fontSize: '1.5rem', fontWeight: 800, color: 'var(--text-main)', display: 'flex', alignItems: 'center', gap: '10px' }}>
            <Shield size={24} color="#10B981" />
            Payment Approval & Explainability Gate
          </h1>
          <p style={{ fontSize: '0.85rem', color: 'var(--text-muted)' }}>
            Every money action is explainable, bounded, and gated behind explicit human authorization before any test payment executes.
          </p>
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
          {renderStatusBadge(intent.status)}
          {renderRiskBadge(intent.risk_level)}
        </div>
      </div>

      {/* Main Two-Column Grid */}
      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1.7fr) minmax(0, 1fr)', gap: '20px', alignItems: 'start' }}>
        {/* Left Column */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: '20px' }}>
          {/* Financial Breakdown Card */}
          <div
            className="glass-card"
            style={{
              padding: '24px',
              background: '#FFFFFF',
              border: '1px solid var(--border-subtle)',
              display: 'flex',
              flexDirection: 'column',
              gap: '18px',
            }}
          >
            <div
              style={{
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                flexWrap: 'wrap',
                gap: '12px',
                paddingBottom: '16px',
                borderBottom: '1px solid var(--border-subtle)',
              }}
            >
              <div>
                <div style={{ fontSize: '0.725rem', fontWeight: 700, textTransform: 'uppercase', letterSpacing: '0.05em', color: 'var(--text-dim)' }}>
                  Proposal Reference
                </div>
                <h3 style={{ fontSize: '1.1rem', fontWeight: 700, color: 'var(--text-main)', marginTop: '4px' }}>
                  Payment Intent #{intent.id}{' '}
                  <span style={{ fontSize: '0.85rem', fontWeight: 500, color: 'var(--text-muted)' }}>
                    for Order #{intent.order_id}
                  </span>
                </h3>
              </div>

              <div style={{ textAlign: 'right' }}>
                <div style={{ fontSize: '0.725rem', fontWeight: 700, textTransform: 'uppercase', letterSpacing: '0.05em', color: 'var(--text-dim)' }}>
                  Requested Amount
                </div>
                <div className="mono" style={{ fontSize: '1.6rem', fontWeight: 800, color: '#059669', marginTop: '2px' }}>
                  ₹{(intent.amount ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2 })}{' '}
                  <span style={{ fontSize: '0.8rem', fontWeight: 600, color: 'var(--text-muted)' }}>
                    {intent.currency || 'INR'}
                  </span>
                </div>
              </div>
            </div>

            {/* Explainability Narrative */}
            <div
              style={{
                padding: '16px',
                borderRadius: '10px',
                background: '#F8FAFC',
                border: '1px solid #E2E8F0',
                display: 'flex',
                flexDirection: 'column',
                gap: '6px',
              }}
            >
              <div style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '0.75rem', fontWeight: 700, textTransform: 'uppercase', letterSpacing: '0.04em', color: '#4F46E5' }}>
                <Info size={15} /> Why this payment is permitted
              </div>
              <p style={{ fontSize: '0.875rem', color: 'var(--text-main)', lineHeight: '1.55' }}>
                {intent.explainability || intent.reason}
              </p>
            </div>

            {/* Bounded Limits & Policy Details */}
            {intent.policy_check && (
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(130px, 1fr))', gap: '12px' }}>
                <div style={{ padding: '12px', borderRadius: '8px', background: '#F9FAFB', border: '1px solid var(--border-subtle)' }}>
                  <div style={{ fontSize: '0.7rem', color: 'var(--text-dim)', fontWeight: 600 }}>Single Limit</div>
                  <div className="mono" style={{ fontSize: '0.95rem', fontWeight: 700, color: 'var(--text-main)', marginTop: '2px' }}>
                    ₹{intent.policy_check.max_transaction_limit.toLocaleString('en-IN')}
                  </div>
                </div>
                <div style={{ padding: '12px', borderRadius: '8px', background: '#F9FAFB', border: '1px solid var(--border-subtle)' }}>
                  <div style={{ fontSize: '0.7rem', color: 'var(--text-dim)', fontWeight: 600 }}>Daily Limit</div>
                  <div className="mono" style={{ fontSize: '0.95rem', fontWeight: 700, color: 'var(--text-main)', marginTop: '2px' }}>
                    ₹{intent.policy_check.daily_limit.toLocaleString('en-IN')}
                  </div>
                </div>
                <div style={{ padding: '12px', borderRadius: '8px', background: '#F9FAFB', border: '1px solid var(--border-subtle)' }}>
                  <div style={{ fontSize: '0.7rem', color: 'var(--text-dim)', fontWeight: 600 }}>Today&apos;s Spend</div>
                  <div className="mono" style={{ fontSize: '0.95rem', fontWeight: 700, color: '#D97706', marginTop: '2px' }}>
                    ₹{intent.policy_check.today_spent.toLocaleString('en-IN')}
                  </div>
                </div>
                <div style={{ padding: '12px', borderRadius: '8px', background: '#F9FAFB', border: '1px solid var(--border-subtle)' }}>
                  <div style={{ fontSize: '0.7rem', color: 'var(--text-dim)', fontWeight: 600 }}>Remaining Daily</div>
                  <div className="mono" style={{ fontSize: '0.95rem', fontWeight: 700, color: '#059669', marginTop: '2px' }}>
                    ₹{intent.policy_check.remaining_daily_limit.toLocaleString('en-IN')}
                  </div>
                </div>
              </div>
            )}
          </div>

          {/* Action Gate Section */}
          {intent.status === 'PENDING_APPROVAL' && (
            <div
              className="glass-card"
              style={{
                padding: '22px 24px',
                background: 'linear-gradient(135deg, #ECFDF5 0%, #FFFFFF 100%)',
                border: '1px solid #6EE7B7',
                display: 'flex',
                flexDirection: 'column',
                gap: '16px',
              }}
            >
              <div style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
                <div
                  style={{
                    width: '40px',
                    height: '40px',
                    borderRadius: '10px',
                    background: '#D1FAE5',
                    border: '1px solid #6EE7B7',
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'center',
                    color: '#059669',
                    flexShrink: 0,
                  }}
                >
                  <Lock size={20} />
                </div>
                <div>
                  <h4 style={{ fontSize: '1rem', fontWeight: 700, color: 'var(--text-main)' }}>
                    Human-in-the-Loop Authorization Gate
                  </h4>
                  <p style={{ fontSize: '0.8rem', color: 'var(--text-muted)', marginTop: '2px' }}>
                    Autonomous money movement is strictly disabled. You must explicitly authorize this charge.
                  </p>
                </div>
              </div>

              <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap' }}>
                <button
                  id="btn-approve-pay"
                  type="button"
                  onClick={handleApproveAndPay}
                  disabled={approving}
                  className="btn btn-primary"
                  style={{
                    flex: 1,
                    minWidth: '200px',
                    padding: '12px 20px',
                    background: 'linear-gradient(135deg, #059669 0%, #10B981 100%)',
                    fontWeight: 700,
                    fontSize: '0.9rem',
                    gap: '8px',
                  }}
                >
                  <Lock size={16} />
                  {approving ? 'Creating Razorpay Order...' : 'APPROVE & PAY'}
                </button>

                <button
                  id="btn-reject-proposal"
                  type="button"
                  onClick={() => setShowRejectModal(true)}
                  disabled={approving}
                  className="btn btn-secondary"
                  style={{
                    padding: '12px 18px',
                    color: '#DC2626',
                    borderColor: '#FCA5A5',
                    fontWeight: 600,
                  }}
                >
                  Reject Proposal
                </button>
              </div>
            </div>
          )}

          {/* Successful Payment Notification */}
          {paymentSuccessData && (
            <div
              className="glass-card"
              style={{
                padding: '20px 24px',
                background: '#ECFDF5',
                border: '1px solid #6EE7B7',
                display: 'flex',
                flexDirection: 'column',
                gap: '12px',
              }}
            >
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', color: '#047857', fontWeight: 800, fontSize: '1rem' }}>
                <CheckCircle size={20} />
                <span>Payment Verified &amp; Order Marked PAID!</span>
              </div>
              <p style={{ fontSize: '0.85rem', color: '#065F46', lineHeight: '1.5' }}>
                Cryptographic HMAC-SHA256 signature verified by the server. Payment ID:{' '}
                <code className="mono">{paymentSuccessData.payment_id}</code>. Order #{paymentSuccessData.order_id} has moved to{' '}
                <strong>PAID</strong> status.
              </p>
              <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap' }}>
                <Link to="/transactions" className="btn btn-primary btn-sm" style={{ background: '#059669', textDecoration: 'none' }}>
                  View in Transactions Ledger →
                </Link>
                <Link to="/orders" className="btn btn-secondary btn-sm" style={{ textDecoration: 'none' }}>
                  View Order List
                </Link>
              </div>
            </div>
          )}
        </div>

        {/* Right Column: Invariants & Meta */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: '20px' }}>
          <div
            className="glass-card"
            style={{
              padding: '20px',
              background: '#FFFFFF',
              border: '1px solid var(--border-subtle)',
              display: 'flex',
              flexDirection: 'column',
              gap: '14px',
            }}
          >
            <h4 style={{ fontSize: '0.775rem', fontWeight: 800, textTransform: 'uppercase', letterSpacing: '0.05em', color: 'var(--text-muted)', display: 'flex', alignItems: 'center', gap: '6px' }}>
              <Shield size={15} color="#6366F1" />
              Safety Guarantee Invariants
            </h4>

            <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'flex', flexDirection: 'column', gap: '10px', fontSize: '0.8rem', color: 'var(--text-muted)', lineHeight: '1.45' }}>
              <li>
                <strong style={{ color: 'var(--text-main)' }}>• Explainable:</strong> Detailed justification is generated deterministically before charging.
              </li>
              <li>
                <strong style={{ color: 'var(--text-main)' }}>• Bounded:</strong> Single payment is bounded to ₹5,000 max &amp; ₹25,000 daily spend limit.
              </li>
              <li>
                <strong style={{ color: 'var(--text-main)' }}>• Gated:</strong> Requires human authorization via explicit <code className="mono">[APPROVE &amp; PAY]</code>.
              </li>
              <li>
                <strong style={{ color: 'var(--text-main)' }}>• Secret Isolation:</strong> Razorpay secret key stays on the server and is never exposed to LLM or frontend.
              </li>
            </ul>
          </div>

          <div
            className="glass-card"
            style={{
              padding: '20px',
              background: '#FFFFFF',
              border: '1px solid var(--border-subtle)',
              display: 'flex',
              flexDirection: 'column',
              gap: '10px',
              fontSize: '0.8rem',
            }}
          >
            <h4 style={{ fontSize: '0.775rem', fontWeight: 800, textTransform: 'uppercase', letterSpacing: '0.05em', color: 'var(--text-muted)', display: 'flex', alignItems: 'center', gap: '6px' }}>
              <Clock size={15} color="#64748B" />
              Metadata &amp; Expiry
            </h4>
            <div style={{ display: 'flex', justifyContent: 'space-between', padding: '6px 0', borderBottom: '1px solid var(--border-subtle)' }}>
              <span style={{ color: 'var(--text-dim)' }}>Proposed At:</span>
              <span style={{ color: 'var(--text-main)', fontWeight: 600 }}>
                {intent.created_at ? new Date(intent.created_at).toLocaleTimeString() : '—'}
              </span>
            </div>
            {intent.approved_by && (
              <div style={{ display: 'flex', justifyContent: 'space-between', padding: '6px 0', borderBottom: '1px solid var(--border-subtle)' }}>
                <span style={{ color: 'var(--text-dim)' }}>Authorized By:</span>
                <span style={{ color: 'var(--text-main)', fontWeight: 600 }}>{intent.approved_by}</span>
              </div>
            )}
            {intent.idempotency_key && (
              <div style={{ display: 'flex', justifyContent: 'space-between', padding: '6px 0' }}>
                <span style={{ color: 'var(--text-dim)' }}>Idempotency Key:</span>
                <span className="mono" style={{ color: 'var(--text-main)', fontSize: '0.75rem' }}>{intent.idempotency_key}</span>
              </div>
            )}
          </div>
        </div>
      </div>

      {/* Razorpay Test-Mode Simulated Checkout Modal */}
      {activeRazorpayOrder && (
        <div
          style={{
            position: 'fixed',
            inset: 0,
            background: 'rgba(15, 23, 42, 0.65)',
            backdropFilter: 'blur(4px)',
            zIndex: 1000,
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'center',
            padding: '16px',
          }}
        >
          <div
            className="glass-card"
            style={{
              width: '100%',
              maxWidth: '440px',
              padding: '24px',
              background: '#FFFFFF',
              border: '1px solid var(--border-subtle)',
              boxShadow: '0 24px 48px rgba(15, 23, 42, 0.25)',
              display: 'flex',
              flexDirection: 'column',
              gap: '16px',
            }}
          >
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', paddingBottom: '12px', borderBottom: '1px solid var(--border-subtle)' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
                <div
                  style={{
                    width: '34px',
                    height: '34px',
                    borderRadius: '8px',
                    background: '#2563EB',
                    color: '#FFFFFF',
                    fontWeight: 900,
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'center',
                  }}
                >
                  R
                </div>
                <div>
                  <h3 style={{ fontSize: '1rem', fontWeight: 700, color: 'var(--text-main)' }}>Razorpay Test Checkout</h3>
                  <span style={{ fontSize: '0.725rem', color: '#2563EB', fontWeight: 600 }}>Test Mode Simulation</span>
                </div>
              </div>
              <button
                type="button"
                onClick={() => setActiveRazorpayOrder(null)}
                className="btn btn-secondary btn-sm"
              >
                ✕ Cancel
              </button>
            </div>

            <div style={{ padding: '14px', borderRadius: '10px', background: '#F8FAFC', border: '1px solid #E2E8F0', display: 'flex', flexDirection: 'column', gap: '8px', fontSize: '0.825rem' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                <span style={{ color: 'var(--text-dim)' }}>Order ID:</span>
                <span className="mono" style={{ fontWeight: 600, color: 'var(--text-main)' }}>{activeRazorpayOrder.razorpay_order_id}</span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                <span style={{ color: 'var(--text-dim)' }}>Amount:</span>
                <span className="mono" style={{ fontWeight: 800, color: '#059669', fontSize: '0.95rem' }}>
                  ₹{(activeRazorpayOrder.amount / 100).toLocaleString('en-IN', { minimumFractionDigits: 2 })}
                </span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                <span style={{ color: 'var(--text-dim)' }}>Smallest Unit:</span>
                <span className="mono" style={{ color: 'var(--text-muted)' }}>{activeRazorpayOrder.amount} paise</span>
              </div>
            </div>

            <div style={{ padding: '12px', borderRadius: '8px', background: '#EFF6FF', border: '1px solid #BFDBFE', fontSize: '0.775rem', color: '#1E40AF', display: 'flex', flexDirection: 'column', gap: '4px' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '6px', fontWeight: 700 }}>
                <CreditCard size={14} /> Simulated Test Instrument
              </div>
              <div>Card: <code className="mono">4111 •••• •••• 1111</code> (Test Card)</div>
              <div>Zero live money is moved. Demonstrates HMAC-SHA256 signature verification.</div>
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: '10px' }}>
              <button
                id="btn-complete-rzp-test"
                type="button"
                onClick={handleSimulateSuccessfulPayment}
                disabled={isProcessingCheckout}
                className="btn btn-primary"
                style={{ width: '100%', padding: '12px', background: '#2563EB', fontWeight: 700 }}
              >
                {isProcessingCheckout ? 'Verifying HMAC Signature...' : 'Simulate Successful Payment'}
              </button>

              <button
                id="btn-decline-rzp-test"
                type="button"
                onClick={handleSimulateBankDecline}
                disabled={isProcessingCheckout}
                className="btn btn-secondary"
                style={{ width: '100%', padding: '10px', color: '#DC2626', borderColor: '#FCA5A5' }}
              >
                Simulate Bank Decline (Test Recovery)
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Reject Proposal Modal */}
      {showRejectModal && (
        <div
          style={{
            position: 'fixed',
            inset: 0,
            background: 'rgba(15, 23, 42, 0.65)',
            backdropFilter: 'blur(4px)',
            zIndex: 1000,
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'center',
            padding: '16px',
          }}
        >
          <div
            className="glass-card"
            style={{
              width: '100%',
              maxWidth: '440px',
              padding: '24px',
              background: '#FFFFFF',
              border: '1px solid var(--border-subtle)',
              boxShadow: '0 24px 48px rgba(15, 23, 42, 0.25)',
              display: 'flex',
              flexDirection: 'column',
              gap: '14px',
            }}
          >
            <h3 style={{ fontSize: '1.05rem', fontWeight: 700, color: 'var(--text-main)', display: 'flex', alignItems: 'center', gap: '8px' }}>
              <XCircle size={20} color="#DC2626" /> Reject Payment Proposal
            </h3>
            <p style={{ fontSize: '0.8rem', color: 'var(--text-muted)' }}>
              Provide a reason for rejecting this AI payment request. It will be recorded in the immutable audit trail.
            </p>
            <div>
              <label style={{ fontSize: '0.775rem', fontWeight: 600, color: 'var(--text-main)', display: 'block', marginBottom: '6px' }}>
                Rejection Reason
              </label>
              <textarea
                value={rejectReason}
                onChange={(e) => setRejectReason(e.target.value)}
                rows={3}
                className="form-input"
                style={{ width: '100%', resize: 'vertical' }}
              />
            </div>
            <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
              <button
                type="button"
                onClick={() => setShowRejectModal(false)}
                className="btn btn-secondary"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={handleReject}
                disabled={rejecting}
                className="btn btn-primary"
                style={{ background: '#DC2626' }}
              >
                {rejecting ? 'Rejecting...' : 'Confirm Rejection'}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
