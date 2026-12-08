import React, { useState, useEffect } from 'react';
import { Link } from 'react-router-dom';
import {
  CreditCard,
  CheckCircle,
  XCircle,
  Clock,
  Activity,
  Layers,
  X,
} from 'lucide-react';
import { paymentService } from '../services/paymentService';
import type { AuthUser, Payment, TransactionDetail } from '../types';

interface TransactionsPageProps {
  authUser?: AuthUser | null;
}

export const TransactionsPage: React.FC<TransactionsPageProps> = ({ authUser }) => {
  const [payments, setPayments] = useState<Payment[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [filter, setFilter] = useState<string>('ALL');
  const [selectedTxDetail, setSelectedTxDetail] = useState<TransactionDetail | null>(null);
  const [razorpayTx, setRazorpayTx] = useState<Payment | null>(null);
  const [processingRazorpay, setProcessingRazorpay] = useState<boolean>(false);

  useEffect(() => {
    loadTransactions();
    const timer = setInterval(() => loadTransactions(true), 5000);
    return () => clearInterval(timer);
  }, [authUser?.id, authUser?.merchant_id, authUser?.customer_id]);

  const loadTransactions = async (silent: boolean = false) => {
    if (!silent) setLoading(true);
    try {
      const custFilter = authUser?.role === 'client' ? authUser.customer_id ?? undefined : undefined;
      const merchFilter = authUser?.role === 'client' ? undefined : authUser?.merchant_id || 1;
      const data = await paymentService.listPayments(merchFilter, 50, custFilter);
      setPayments(data);
    } catch (err) {
      console.error('Failed to load transactions:', err);
    } finally {
      if (!silent) setLoading(false);
    }
  };

  const handleOpenDetail = async (paymentId: number) => {
    try {
      const detail = await paymentService.getTransactionDetail(paymentId);
      setSelectedTxDetail(detail);
    } catch (err) {
      console.error('Failed to load transaction detail:', err);
    }
  };

  const handleRazorpaySuccess = async () => {
    if (!razorpayTx) return;
    setProcessingRazorpay(true);
    try {
      let rzpOrderId = razorpayTx.razorpay_order_id;
      const intentId = razorpayTx.payment_intent_id || 0;

      if ((!rzpOrderId || razorpayTx.status === 'PENDING_APPROVAL') && intentId) {
        const approved = await paymentService.approvePayment(
          intentId,
          authUser?.name || 'Client',
          authUser?.role === 'client'
            ? 'Auto-approved via Client Review & Pay'
            : 'Razorpay checkout completed'
        );
        rzpOrderId = approved.razorpay_order_id || rzpOrderId;
      }

      if (rzpOrderId) {
        await paymentService.verifyPayment({
          payment_intent_id: intentId,
          razorpay_order_id: rzpOrderId,
          razorpay_payment_id: `pay_test_${Date.now()}`,
          razorpay_signature: '',
        });
      }
      setRazorpayTx(null);
      await loadTransactions();
    } catch (err) {
      console.error('Razorpay verify failed:', err);
    } finally {
      setProcessingRazorpay(false);
    }
  };

  const handleRazorpayFailure = async () => {
    if (!razorpayTx) return;
    setProcessingRazorpay(true);
    try {
      await paymentService.simulateFailure(razorpayTx.id, 'Simulated Razorpay Card Declined');
      setRazorpayTx(null);
      await loadTransactions();
    } catch (err) {
      console.error('Razorpay failure simulation failed:', err);
    } finally {
      setProcessingRazorpay(false);
    }
  };

  const filteredPayments = payments.filter((p) => {
    if (authUser?.role === 'client') {
      const orderOk =
        p.order_status === 'CONFIRMED' ||
        p.order_status === 'PAID' ||
        p.status === 'CAPTURED';
      if (!orderOk || p.status === 'FAILED') return false;
    } else {
      if (p.status === 'PENDING_APPROVAL') return false;
    }
    if (filter === 'ALL') return true;
    return p.status === filter;
  });

  // Only show optional columns when at least one individual transaction has a present value
  const hasOrderId = filteredPayments.some((p) => p.order_id !== undefined && p.order_id !== null);
  const hasMethod = filteredPayments.some((p) => Boolean(p.payment_method));
  const hasCreatedAt = filteredPayments.some((p) => Boolean(p.created_at));

  const getStatusBadge = (status: string) => {
    switch (status) {
      case 'CAPTURED':
        return (
          <span className="status-pill status-confirmed">
            <CheckCircle size={12} /> CAPTURED (PAID)
          </span>
        );
      case 'FAILED':
        return (
          <span className="status-pill status-cancelled">
            <XCircle size={12} /> FAILED
          </span>
        );
      case 'PENDING':
      case 'PENDING_APPROVAL':
        return (
          <span className="status-pill status-pending">
            <Clock size={12} /> {status}
          </span>
        );
      default:
        return <span className="status-pill status-failed">{status}</span>;
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '20px', width: '100%' }}>
      {/* Header */}
      <div
        className="glass-card"
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: '16px',
        }}
      >
        <div>
          <h2
            style={{
              fontSize: '1.35rem',
              fontWeight: 800,
              color: '#1A1A1B',
              display: 'flex',
              alignItems: 'center',
              gap: '10px',
            }}
          >
            <CreditCard size={22} color="#F34A10" />
            {authUser?.role === 'client' ? 'My Transactions' : 'Transaction Ledger'}
          </h2>
          <p style={{ fontSize: '0.84rem', color: '#7B8384', marginTop: '2px' }}>
            {authUser?.role === 'client'
              ? 'View your order payments and complete any pending transactions.'
              : 'Track customer payments, Razorpay IDs, and transaction statuses.'}
          </p>
        </div>

        {/* Filter Buttons */}
        <div style={{ display: 'flex', alignItems: 'center', gap: '6px', background: '#F3F3F4', padding: '4px', borderRadius: '8px', border: '1px solid #E5E7EB' }}>
          {(authUser?.role === 'client'
            ? ['ALL', 'CAPTURED', 'PENDING_APPROVAL', 'FAILED']
            : ['ALL', 'CAPTURED', 'PENDING', 'FAILED']
          ).map((f) => (
            <button
              key={f}
              type="button"
              onClick={() => setFilter(f)}
              className="btn btn-sm"
              style={{
                background: filter === f ? '#F34A10' : 'transparent',
                color: filter === f ? '#FFFFFF' : '#5B595A',
                border: 'none',
              }}
            >
              {f}
            </button>
          ))}
        </div>
      </div>

      {/* Transactions Table */}
      <div className="table-container" style={{ boxShadow: 'var(--shadow-card)' }}>
        {loading ? (
          <div style={{ padding: '48px', textAlign: 'center', color: '#7B8384' }}>
            <Activity size={28} color="#F34A10" style={{ margin: '0 auto 10px' }} />
            <p style={{ fontSize: '0.88rem' }}>Loading transactions...</p>
          </div>
        ) : filteredPayments.length === 0 ? (
          <div style={{ padding: '48px', textAlign: 'center', color: '#7B8384' }}>
            <CreditCard size={36} color="#9CA3AF" style={{ margin: '0 auto 10px' }} />
            <h3 style={{ fontSize: '1rem', fontWeight: 700, color: '#1A1A1B' }}>
              No Transactions Found
            </h3>
            <p style={{ fontSize: '0.82rem', marginTop: '4px' }}>
              Simulate an order and approve a payment to generate individual transaction rows.
            </p>
          </div>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Payment ID</th>
                {hasOrderId && <th>Order ID</th>}
                <th>Customer</th>
                <th>Amount</th>
                <th>Status</th>
                {hasMethod && <th>Method</th>}
                <th>Razorpay ID</th>
                {hasCreatedAt && <th>Timestamp</th>}
                <th style={{ textAlign: 'right' }}>Action</th>
              </tr>
            </thead>
            <tbody>
              {filteredPayments.map((p) => (
                <tr key={p.id}>
                  <td className="mono cell-highlight">#{p.id}</td>
                  {hasOrderId && (
                    <td className="mono" style={{ color: '#1D4ED8', fontWeight: 600 }}>
                      {p.order_id ? `Order #${p.order_id}` : ''}
                    </td>
                  )}
                  <td style={{ fontSize: '0.85rem', color: 'var(--text-main)' }}>
                    {(authUser?.role === 'client' ? authUser.name : null) ||
                      p.customer_name ||
                      (p.customer_id ? `Customer #${p.customer_id}` : '—')}
                  </td>
                  <td style={{ fontWeight: 700, color: '#15803D' }}>
                    {p.amount !== undefined && p.amount !== null
                      ? `₹${p.amount.toLocaleString('en-IN', { minimumFractionDigits: 2 })}`
                      : ''}
                  </td>
                  <td>
                    {(p.status === 'PENDING' || p.status === 'PENDING_APPROVAL') ? (
                      p.payment_intent_id && authUser?.role !== 'client' ? (
                        <Link
                          to={`/payment-approval/${p.payment_intent_id}`}
                          style={{ textDecoration: 'none' }}
                          title="Open Payment Approval & Razorpay Checkout"
                        >
                          {getStatusBadge(p.status)}
                        </Link>
                      ) : (
                        <button
                          type="button"
                          onClick={() => setRazorpayTx(p)}
                          style={{ background: 'none', border: 'none', padding: 0, cursor: 'pointer' }}
                          title={authUser?.role === 'client' ? 'Click to review and pay' : 'Click to test payment with Razorpay'}
                        >
                          {getStatusBadge(p.status)}
                        </button>
                      )
                    ) : (
                      p.status ? getStatusBadge(p.status) : null
                    )}
                  </td>
                  {hasMethod && (
                    <td className="mono" style={{ fontSize: '0.78rem', color: '#5B595A' }}>
                      {p.payment_method || ''}
                    </td>
                  )}
                  <td className="mono" style={{ fontSize: '0.78rem', color: '#7B8384' }}>
                    {p.razorpay_payment_id || p.razorpay_order_id || '—'}
                  </td>
                  {hasCreatedAt && (
                    <td style={{ fontSize: '0.8rem', color: '#5B595A' }}>
                      {p.created_at ? new Date(p.created_at).toLocaleString() : ''}
                    </td>
                  )}
                  <td style={{ textAlign: 'right', display: 'flex', justifyContent: 'flex-end', gap: '8px' }}>
                    {(p.status === 'PENDING' || p.status === 'PENDING_APPROVAL') && (
                      p.payment_intent_id && authUser?.role !== 'client' ? (
                        <Link
                          to={`/payment-approval/${p.payment_intent_id}`}
                          className="btn btn-primary btn-sm"
                          style={{ textDecoration: 'none' }}
                        >
                          Pay
                        </Link>
                      ) : (
                        <button
                          type="button"
                          onClick={() => setRazorpayTx(p)}
                          className="btn btn-primary btn-sm"
                        >
                          Pay
                        </button>
                      )
                    )}
                    {authUser?.role !== 'client' && (
                      <button
                        type="button"
                        onClick={() => handleOpenDetail(p.id)}
                        className="btn btn-secondary btn-sm"
                      >
                        Explain Decision →
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {/* Decision Chain & Transaction Explainability Modal */}
      {selectedTxDetail && (
        <div className="modal-overlay">
          <div className="modal-dialog" style={{ maxWidth: '680px' }}>
            <div className="modal-header">
              <div>
                <span style={{ fontSize: '0.72rem', color: '#7B8384', textTransform: 'uppercase', fontWeight: 700 }}>
                  Explainable Decision Chain
                </span>
                <h3 className="modal-title">
                  Transaction #{selectedTxDetail.payment.id} Detail
                </h3>
              </div>
              <button
                type="button"
                className="modal-close"
                onClick={() => setSelectedTxDetail(null)}
                aria-label="Close"
              >
                <X size={18} />
              </button>
            </div>

            <div className="modal-content" style={{ display: 'flex', flexDirection: 'column', gap: '18px' }}>
              {/* Table of Present Fields */}
              <div className="table-container">
                <table className="data-table">
                  <tbody>
                    {selectedTxDetail.payment.amount !== undefined && selectedTxDetail.payment.amount !== null && (
                      <tr>
                        <th style={{ width: '180px' }}>Order Total</th>
                        <td style={{ fontWeight: 800, color: '#15803D' }}>
                          ₹{selectedTxDetail.payment.amount.toLocaleString('en-IN', { minimumFractionDigits: 2 })}
                        </td>
                      </tr>
                    )}
                    {selectedTxDetail.payment.status && (
                      <tr>
                        <th>Status</th>
                        <td>{getStatusBadge(selectedTxDetail.payment.status)}</td>
                      </tr>
                    )}
                    {selectedTxDetail.payment.payment_method && (
                      <tr>
                        <th>Payment Method</th>
                        <td className="mono">{selectedTxDetail.payment.payment_method}</td>
                      </tr>
                    )}
                    {selectedTxDetail.payment.razorpay_order_id && (
                      <tr>
                        <th>Razorpay Order</th>
                        <td className="mono">{selectedTxDetail.payment.razorpay_order_id}</td>
                      </tr>
                    )}
                  </tbody>
                </table>
              </div>

              {/* Decision Narrative Chain */}
              {selectedTxDetail.decision_chain && selectedTxDetail.decision_chain.length > 0 && (
                <div>
                  <h4
                    style={{
                      fontSize: '0.78rem',
                      textTransform: 'uppercase',
                      letterSpacing: '0.05em',
                      color: '#F34A10',
                      fontWeight: 700,
                      display: 'flex',
                      alignItems: 'center',
                      gap: '6px',
                      marginBottom: '10px',
                    }}
                  >
                    <Layers size={15} />
                    Step-by-Step Decision Rationale
                  </h4>
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
                    {selectedTxDetail.decision_chain.map((step, idx) => (
                      <div
                        key={idx}
                        style={{
                          padding: '10px 12px',
                          borderRadius: '8px',
                          background: '#F9FAFB',
                          border: '1px solid #E5E7EB',
                          fontSize: '0.82rem',
                          color: '#1A1A1B',
                          display: 'flex',
                          alignItems: 'flex-start',
                          gap: '10px',
                        }}
                      >
                        <span
                          style={{
                            width: '20px',
                            height: '20px',
                            borderRadius: '50%',
                            background: '#FEF2EE',
                            color: '#F34A10',
                            display: 'flex',
                            alignItems: 'center',
                            justifyContent: 'center',
                            fontWeight: 700,
                            fontSize: '0.72rem',
                            flexShrink: 0,
                          }}
                        >
                          {idx + 1}
                        </span>
                        <span style={{ lineHeight: 1.5 }}>{step}</span>
                      </div>
                    ))}
                  </div>
                </div>
              )}

              {/* Related Order Items */}
              {selectedTxDetail.order?.items && selectedTxDetail.order.items.length > 0 && (
                <div>
                  <h4
                    style={{
                      fontSize: '0.78rem',
                      textTransform: 'uppercase',
                      letterSpacing: '0.05em',
                      color: '#5B595A',
                      fontWeight: 700,
                      marginBottom: '8px',
                    }}
                  >
                    Order Items
                  </h4>
                  <div className="table-container">
                    <table className="data-table">
                      <thead>
                        <tr>
                          <th>Item</th>
                          <th style={{ textAlign: 'right' }}>Qty</th>
                          <th style={{ textAlign: 'right' }}>Subtotal</th>
                        </tr>
                      </thead>
                      <tbody>
                        {selectedTxDetail.order.items.map((item: any, idx: number) => (
                          <tr key={idx}>
                            <td className="cell-highlight">{item.name}</td>
                            <td style={{ textAlign: 'right' }}>{item.quantity}</td>
                            <td style={{ textAlign: 'right', fontWeight: 700, color: '#1A1A1B' }}>
                              ₹{(item.quantity * item.unit_price).toLocaleString('en-IN')}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      {/* Client Review & Pay / Razorpay Test Checkout Modal */}
      {razorpayTx && (
        <div className="modal-overlay">
          <div className="modal-dialog" style={{ maxWidth: '460px' }}>
            <div className="modal-header">
              <div>
                <span style={{ fontSize: '0.72rem', color: '#7B8384', textTransform: 'uppercase', fontWeight: 700 }}>
                  {authUser?.role === 'client' ? 'Payment Review & Confirmation' : 'Razorpay Test Checkout'}
                </span>
                <h3 className="modal-title">
                  {authUser?.role === 'client'
                    ? `Order #${razorpayTx.order_id} — Review & Pay`
                    : `Transaction #${razorpayTx.id} — Order #${razorpayTx.order_id}`}
                </h3>
              </div>
              <button
                type="button"
                className="modal-close"
                onClick={() => setRazorpayTx(null)}
                aria-label="Close"
              >
                <X size={18} />
              </button>
            </div>
            <div className="modal-content" style={{ display: 'flex', flexDirection: 'column', gap: '14px' }}>
              <div className="glass-card" style={{ padding: '14px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <div>
                  <div style={{ fontSize: '0.78rem', color: 'var(--text-dim)' }}>
                    {authUser?.role === 'client' ? 'Transaction' : 'Razorpay Order'}
                  </div>
                  <div className="mono" style={{ fontSize: '0.88rem', fontWeight: 700 }}>
                    {authUser?.role === 'client'
                      ? `Payment #${razorpayTx.id} • Order #${razorpayTx.order_id}`
                      : (razorpayTx.razorpay_order_id || 'Auto-generated on Pay')}
                  </div>
                </div>
                <div style={{ textAlign: 'right' }}>
                  <div style={{ fontSize: '0.78rem', color: 'var(--text-dim)' }}>Amount</div>
                  <div className="mono" style={{ fontSize: '1.15rem', fontWeight: 800, color: '#15803D' }}>
                    ₹{razorpayTx.amount.toLocaleString('en-IN', { minimumFractionDigits: 2 })}
                  </div>
                </div>
              </div>
              {authUser?.role === 'client' ? (
                <>
                  <p style={{ fontSize: '0.84rem', color: '#5B595A', margin: 0 }}>
                    Click <strong>Review &amp; Pay</strong> to automatically approve and complete this payment.
                  </p>
                  <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
                    <button
                      type="button"
                      className="btn btn-secondary"
                      disabled={processingRazorpay}
                      onClick={() => setRazorpayTx(null)}
                    >
                      Cancel
                    </button>
                    <button
                      type="button"
                      className="btn btn-primary"
                      disabled={processingRazorpay}
                      onClick={handleRazorpaySuccess}
                    >
                      {processingRazorpay ? 'Approving & Paying...' : 'Review & Pay'}
                    </button>
                  </div>
                </>
              ) : (
                <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
                  <button
                    type="button"
                    className="btn btn-secondary"
                    disabled={processingRazorpay}
                    onClick={handleRazorpayFailure}
                  >
                    Simulate Payment Failure
                  </button>
                  <button
                    type="button"
                    className="btn btn-primary"
                    disabled={processingRazorpay}
                    onClick={handleRazorpaySuccess}
                  >
                    {processingRazorpay ? 'Processing...' : 'Simulate Payment Success'}
                  </button>
                </div>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
