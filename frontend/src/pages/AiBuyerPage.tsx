import React, { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { AuthUser, BuyerProductOption, Customer, ExternalOffer, ExternalProduct, Merchant, AIOrderResponse, PaymentIntent, RecommendedAddon } from '../types';
import { buyerService } from '../services/buyerService';
import { customerService } from '../services/customerService';
import { merchantService } from '../services/merchantService';
import {
  Bot,
  Send,
  Sparkles,
  ShoppingBag,
  CheckCircle2,
  AlertCircle,
  RefreshCw,
  ArrowRight,
  PackageCheck,
  Shield,
  CreditCard,
  Lock,
  ExternalLink,
} from 'lucide-react';

interface AiBuyerPageProps {
  currentMerchant: Merchant | null;
  onSelectMerchant?: (merchant: Merchant) => void;
  authUser?: AuthUser | null;
}

interface BuyerMessage {
  id: string;
  sender: 'user' | 'buyer_agent';
  text: string;
  candidates?: BuyerProductOption[];
  externalProducts?: ExternalProduct[];
  externalOffers?: ExternalOffer[];
  selectedProduct?: BuyerProductOption | null;
  orderCreated?: AIOrderResponse | null;
  paymentIntent?: PaymentIntent | null;
  executionSteps?: string[];
  timestamp: Date;
}

const QUICK_BUYER_PROMPTS = [
  'I need running shoes under ₹3000.',
  'Find me a sports t-shirt under ₹1000.',
  'Find high performance marathon shoes.',
  'Buy the Velocity Running Shoes.',
  'Find accessories under ₹800.',
];

export const AiBuyerPage: React.FC<AiBuyerPageProps> = ({ currentMerchant, onSelectMerchant, authUser }) => {
  const [messages, setMessages] = useState<BuyerMessage[]>([]);
  const [inputMessage, setInputMessage] = useState('');
  const [loading, setLoading] = useState(false);
  const [selectedProduct, setSelectedProduct] = useState<BuyerProductOption | null>(null);
  const [merchants, setMerchants] = useState<Merchant[]>([]);
  const [storeFilterId, setStoreFilterId] = useState<number>(0);
  const [sourceMode, setSourceMode] = useState<'both' | 'merchants' | 'external'>('both');
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [selectedCustomerId, setSelectedCustomerId] = useState<number>(authUser?.customer_id || 1);
  const [orderQuantity, setOrderQuantity] = useState<number>(1);
  const [orderingLoading, setOrderingLoading] = useState(false);
  const [latestOrder, setLatestOrder] = useState<AIOrderResponse | null>(null);
  const [latestPaymentIntent, setLatestPaymentIntent] = useState<PaymentIntent | null>(null);
  const [recommendedAddons, setRecommendedAddons] = useState<RecommendedAddon[]>([]);
  const [addingAddonId, setAddingAddonId] = useState<number | null>(null);
  const [addedAddonIds, setAddedAddonIds] = useState<number[]>([]);
  const [orderNotice, setOrderNotice] = useState<{ type: 'success' | 'error'; message: string } | null>(null);

  const chatEndRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    merchantService
      .getMerchants()
      .then((list) => setMerchants(list))
      .catch(() => {});
  }, []);

  useEffect(() => {
    if (authUser?.customer_id) {
      setSelectedCustomerId(authUser.customer_id);
      return;
    }
    customerService
      .getCustomers()
      .then((list) => {
        setCustomers(list);
        if (list.length > 0) {
          setSelectedCustomerId(list[0].id);
        }
      })
      .catch(() => {});
  }, [authUser]);

  useEffect(() => {
    // Initial welcome message
    setMessages([
      {
        id: 'init-buyer',
        sender: 'buyer_agent',
        text: "👋 Hello! Tell me what you're looking for (e.g., running shoes under ₹3000, yoga mat, or gym gloves) and I'll check live stock across stores and help you place an order.",
        timestamp: new Date(),
      },
    ]);
  }, [currentMerchant]);

  useEffect(() => {
    chatEndRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages, loading]);

  const handleSendMessage = async (textToSend?: string) => {
    const text = (textToSend || inputMessage).trim();
    if (!text || loading) return;

    const userMsg: BuyerMessage = {
      id: `user-${Date.now()}`,
      sender: 'user',
      text,
      timestamp: new Date(),
    };

    setMessages((prev) => [...prev, userMsg]);
    setInputMessage('');
    setLoading(true);

    try {
      const response = await buyerService.chat(storeFilterId, text, storeFilterId === 0, sourceMode);

      const agentMsg: BuyerMessage = {
        id: `buyer-${Date.now()}`,
        sender: 'buyer_agent',
        text: response.response,
        candidates: response.candidates,
        externalProducts: response.external_products,
        externalOffers: response.external_offers,
        selectedProduct: response.selected_product,
        orderCreated: response.order_created,
        paymentIntent: response.payment_intent,
        executionSteps: response.execution_steps,
        timestamp: new Date(),
      };

      setMessages((prev) => [...prev, agentMsg]);

      if (response.selected_product) {
        setSelectedProduct(response.selected_product);
      }
      if (response.order_created) {
        setLatestOrder(response.order_created);
      }
      if (response.payment_intent) {
        setLatestPaymentIntent(response.payment_intent);
      }
    } catch (err: any) {
      setMessages((prev) => [
        ...prev,
        {
          id: `err-${Date.now()}`,
          sender: 'buyer_agent',
          text: `⚠️ **AI Buyer Communication Error:** ${err.message || 'Failed to reach AI Commerce interface.'}`,
          timestamp: new Date(),
        },
      ]);
    } finally {
      setLoading(false);
    }
  };

  const handleCreateOrder = async (product: BuyerProductOption) => {
    if (!currentMerchant) return;
    try {
      setOrderingLoading(true);
      setOrderNotice(null);

      const targetMerchantId = product.merchant_id || currentMerchant?.id || 1;
      const idempotencyKey = `buyer-sim-key-${Date.now()}`;
      const simRes = await buyerService.simulateOrder(
        targetMerchantId,
        product.id,
        orderQuantity,
        idempotencyKey,
        selectedCustomerId
      );

      if (simRes.success && simRes.order) {
        setLatestOrder(simRes.order);
        setRecommendedAddons(simRes.recommended_addons || []);
        setAddedAddonIds([]);
        setSelectedProduct((prev) =>
          prev && prev.id === product.id
            ? {
                ...prev,
                stock_quantity: Math.max(0, prev.stock_quantity - orderQuantity),
                availability: prev.stock_quantity - orderQuantity > 0 ? 'IN_STOCK' : 'OUT_OF_STOCK',
              }
            : prev
        );
        if (simRes.payment_intent) {
          setLatestPaymentIntent(simRes.payment_intent);
        }
        setOrderNotice({
          type: 'success',
          message: `Order #${simRes.order.order_id} created at ${simRes.order.merchant_name || `Store #${simRes.order.merchant_id}`} for ₹${simRes.order.total_amount}.`,
        });

        // Add confirmation to chat
        setMessages((prev) => [
          ...prev,
          {
            id: `order-conf-${Date.now()}`,
            sender: 'buyer_agent',
            text: `🎉 **Order #${simRes.order!.order_id} Placed & Payment Intent Proposed!**\n\n${simRes.explainability}`,
            orderCreated: simRes.order,
            paymentIntent: simRes.payment_intent,
            timestamp: new Date(),
          },
        ]);
      } else {
        setOrderNotice({
          type: 'error',
          message: simRes.error_message || 'Order simulation failed.',
        });
      }
    } catch (err: any) {
      setOrderNotice({
        type: 'error',
        message: err.message || 'Failed to submit order.',
      });
    } finally {
      setOrderingLoading(false);
    }
  };

  const handleAddAddon = async (addon: RecommendedAddon) => {
    if (!currentMerchant || !latestOrder) return;
    try {
      setAddingAddonId(addon.product_id);
      const res = await buyerService.addAddon({
        merchant_id: currentMerchant.id,
        order_id: latestOrder.order_id,
        payment_intent_id: latestPaymentIntent?.id,
        product_id: addon.product_id,
        discount_percentage: addon.discount_percentage,
        campaign_id: addon.campaign_id,
      });
      if (res.success && res.order) {
        setLatestOrder(res.order);
        if (res.payment_intent) {
          setLatestPaymentIntent(res.payment_intent);
        }
        setAddedAddonIds((prev) => [...prev, addon.product_id]);
      }
    } catch (err: any) {
      setOrderNotice({
        type: 'error',
        message: err?.message || 'Could not add discounted item to order.',
      });
    } finally {
      setAddingAddonId(null);
    }
  };

  const handleRemoveAddon = async (addon: RecommendedAddon) => {
    if (!currentMerchant || !latestOrder) return;
    try {
      setAddingAddonId(addon.product_id);
      const res = await buyerService.removeAddon({
        merchant_id: currentMerchant.id,
        order_id: latestOrder.order_id,
        payment_intent_id: latestPaymentIntent?.id,
        product_id: addon.product_id,
      });
      if (res.success && res.order) {
        setLatestOrder(res.order);
        if (res.payment_intent) {
          setLatestPaymentIntent(res.payment_intent);
        }
        setAddedAddonIds((prev) => prev.filter((id) => id !== addon.product_id));
      }
    } catch (err: any) {
      setOrderNotice({
        type: 'error',
        message: err?.message || 'Could not remove item from order.',
      });
    } finally {
      setAddingAddonId(null);
    }
  };

  return (
    <div
      style={{
        display: 'grid',
        gridTemplateColumns: 'minmax(0, 1.4fr) minmax(0, 1fr)',
        gap: '20px',
        height: 'calc(100vh - 140px)',
        minHeight: 0,
        width: '100%',
      }}
    >
      {/* Left Pane: Conversational AI Buyer Chat */}
      <div
        style={{
          display: 'flex',
          flexDirection: 'column',
          gap: '14px',
          height: '100%',
          minHeight: 0,
          minWidth: 0,
        }}
      >
        {/* Header */}
        <div
          style={{
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            paddingBottom: '8px',
            borderBottom: '1px solid var(--border-subtle)',
          }}
        >
          <div>
            <h2 style={{ fontSize: '1.15rem', fontWeight: 700, display: 'flex', alignItems: 'center', gap: '8px' }}>
              <Bot size={20} color="#38BDF8" /> AI Shopping Assistant
            </h2>
            <p style={{ fontSize: '0.775rem', color: 'var(--text-dim)' }}>
              Ask for any product, budget, or store to check live stock and place your order.
            </p>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px', flexWrap: 'wrap' }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
              <span style={{ fontSize: '0.78rem', color: 'var(--text-dim)', fontWeight: 600 }}>Source:</span>
              <select
                className="form-input"
                value={sourceMode}
                onChange={(e) => setSourceMode(e.target.value as 'both' | 'merchants' | 'external')}
                style={{ padding: '4px 10px', fontSize: '0.82rem', minWidth: '175px' }}
              >
                <option value="both">Merchants + Amazon/Web</option>
                <option value="merchants">Registered Merchants Only</option>
                <option value="external">Amazon &amp; External Web</option>
              </select>
            </div>
            {merchants.length > 0 && sourceMode !== 'external' && (
              <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                <span style={{ fontSize: '0.78rem', color: 'var(--text-dim)', fontWeight: 600 }}>Store:</span>
                <select
                  className="form-input"
                  value={storeFilterId}
                  onChange={(e) => {
                    const id = Number(e.target.value);
                    setStoreFilterId(id);
                    if (id > 0 && onSelectMerchant) {
                      const found = merchants.find((m) => m.id === id);
                      if (found) {
                        localStorage.setItem('vendex_selected_merchant_id', String(found.id));
                        onSelectMerchant(found);
                      }
                    }
                  }}
                  style={{ padding: '4px 10px', fontSize: '0.82rem', minWidth: '185px' }}
                >
                  <option value={0}>All Merchant Stores</option>
                  {merchants.map((m) => (
                    <option key={m.id} value={m.id}>
                      {m.name} (#{m.id})
                    </option>
                  ))}
                </select>
              </div>
            )}
          </div>
        </div>

        {/* Chat History */}
        <div
          style={{
            flex: 1,
            overflowY: 'auto',
            display: 'flex',
            flexDirection: 'column',
            gap: '18px',
            paddingRight: '6px',
          }}
        >
          {messages.map((msg) => (
            <div
              key={msg.id}
              style={{
                display: 'flex',
                flexDirection: 'column',
                alignItems: msg.sender === 'user' ? 'flex-end' : 'flex-start',
                gap: '8px',
              }}
            >
              <div
                style={{
                  maxWidth: msg.sender === 'user' ? '75%' : '90%',
                  padding: '14px 18px',
                  borderRadius: '14px',
                  background:
                    msg.sender === 'user'
                      ? '#F34A10'
                      : '#FFFFFF',
                  border: msg.sender === 'user' ? 'none' : '1px solid #E5E7EB',
                  color: msg.sender === 'user' ? '#FFFFFF' : '#1A1A1B',
                  fontSize: '0.875rem',
                  lineHeight: '1.5',
                  whiteSpace: 'pre-wrap',
                }}
              >
                {msg.text}
              </div>

              {/* Candidate Products Returned */}
              {msg.candidates && msg.candidates.length > 0 && (
                <div style={{ width: '100%', display: 'flex', flexDirection: 'column', gap: '8px', marginTop: '4px' }}>
                  {msg.candidates.map((cand) => (
                    <div
                      key={cand.id}
                      className="glass-card"
                      style={{
                        display: 'flex',
                        justifyContent: 'space-between',
                        alignItems: 'center',
                        padding: '12px 14px',
                        background: '#F3F3F4',
                        border: '1px solid var(--border-subtle)',
                      }}
                    >
                      <div>
                        <div style={{ fontWeight: 700, color: 'var(--text-main)', fontSize: '0.9rem' }}>
                          {cand.name}
                        </div>
                        <div style={{ fontSize: '0.75rem', color: 'var(--text-dim)', marginTop: '2px' }}>
                          Category: {cand.category} • Score: {cand.relevance_score}
                        </div>
                        {cand.merchant_name && (
                          <div style={{ fontSize: '0.725rem', color: '#818cf8', fontWeight: 600, marginTop: '2px' }}>
                            Store: {cand.merchant_name}
                          </div>
                        )}
                        {cand.reason && (
                          <div style={{ fontSize: '0.725rem', color: '#34d399', marginTop: '2px' }}>
                            {cand.reason}
                          </div>
                        )}
                      </div>

                      <div style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
                        <div className="mono" style={{ fontWeight: 700, color: '#38bdf8', fontSize: '0.95rem' }}>
                          ₹{cand.price.toLocaleString()}
                        </div>
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={orderingLoading}
                          onClick={() => {
                            setSelectedProduct(cand);
                            handleCreateOrder(cand);
                          }}
                          style={{ gap: '4px', fontSize: '0.75rem', padding: '4px 10px' }}
                        >
                          {orderingLoading && selectedProduct?.id === cand.id ? (
                            <>
                              <RefreshCw size={12} className="spinning" /> Creating...
                            </>
                          ) : (
                            <>
                              Select & Order <ArrowRight size={12} />
                            </>
                          )}
                        </button>
                      </div>
                    </div>
                  ))}
                </div>
              )}
              {/* Live External E-Commerce Products */}
              {msg.externalProducts && msg.externalProducts.length > 0 && (
                <div style={{ width: '100%', display: 'flex', flexDirection: 'column', gap: '6px', marginTop: '4px' }}>
                  <div style={{ fontSize: '0.72rem', fontWeight: 700, color: '#38bdf8', textTransform: 'uppercase' }}>
                    Live External E-Commerce Products
                  </div>
                  {msg.externalProducts.map((ep, idx) => (
                    <div
                      key={`${ep.store_name}-${ep.name}-${idx}`}
                      className="glass-card"
                      style={{
                        display: 'flex',
                        justifyContent: 'space-between',
                        alignItems: 'center',
                        padding: '10px 14px',
                        background: 'rgba(56, 189, 248, 0.06)',
                        border: '1px solid rgba(56, 189, 248, 0.25)',
                      }}
                    >
                      <div>
                        <div style={{ fontWeight: 700, fontSize: '0.88rem', color: 'var(--text-main)' }}>
                          {ep.name}
                        </div>
                        <div style={{ fontSize: '0.74rem', color: 'var(--text-dim)' }}>
                          {ep.store_name} · {ep.category} · {ep.availability}
                        </div>
                      </div>
                      <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
                        <div style={{ textAlign: 'right' }}>
                          <div className="mono" style={{ fontWeight: 700, color: '#38bdf8', fontSize: '0.9rem' }}>
                            ₹{ep.price.toLocaleString()}
                          </div>
                          {ep.original_price_display && (
                            <div style={{ fontSize: '0.7rem', color: 'var(--text-dim)' }}>
                              {ep.original_price_display}
                            </div>
                          )}
                        </div>
                        <a
                          href={ep.url}
                          target="_blank"
                          rel="noopener noreferrer"
                          className="btn btn-secondary btn-sm"
                          style={{ gap: '5px', textDecoration: 'none', whiteSpace: 'nowrap' }}
                        >
                          View <ExternalLink size={12} />
                        </a>
                      </div>
                    </div>
                  ))}
                </div>
              )}

              {/* External E-Commerce Marketplace Links (Amazon, Flipkart, etc.) */}
              {msg.externalOffers && msg.externalOffers.length > 0 && (
                <div style={{ width: '100%', display: 'flex', flexDirection: 'column', gap: '6px', marginTop: '4px' }}>
                  <div style={{ fontSize: '0.72rem', fontWeight: 700, color: 'var(--text-dim)', textTransform: 'uppercase' }}>
                    External E-Commerce Comparison
                  </div>
                  {msg.externalOffers.map((ext, idx) => (
                    <div
                      key={`${ext.store_name}-${idx}`}
                      className="glass-card"
                      style={{
                        display: 'flex',
                        justifyContent: 'space-between',
                        alignItems: 'center',
                        padding: '10px 14px',
                        background: 'rgba(245, 158, 11, 0.06)',
                        border: '1px solid rgba(245, 158, 11, 0.25)',
                      }}
                    >
                      <div>
                        <div style={{ fontWeight: 700, fontSize: '0.86rem', color: 'var(--text-main)' }}>
                          {ext.store_name} — &ldquo;{ext.query}&rdquo;
                        </div>
                        {ext.note && (
                          <div style={{ fontSize: '0.74rem', color: 'var(--text-dim)' }}>
                            {ext.note}
                          </div>
                        )}
                      </div>
                      <a
                        href={ext.url}
                        target="_blank"
                        rel="noopener noreferrer"
                        className="btn btn-secondary btn-sm"
                        style={{ gap: '6px', textDecoration: 'none', whiteSpace: 'nowrap' }}
                      >
                        Search on {ext.store_name} <ExternalLink size={12} />
                      </a>
                    </div>
                  ))}
                </div>
              )}
            </div>
          ))}

          {loading && (
            <div style={{ display: 'flex', alignItems: 'center', gap: '8px', color: 'var(--text-dim)', fontSize: '0.8rem' }}>
              <RefreshCw size={14} className="spinning" />
              <span>AI Buyer is querying merchant manifest and catalog endpoints...</span>
            </div>
          )}
          <div ref={chatEndRef} />
        </div>

        {/* Quick Suggestion Chips */}
        <div style={{ display: 'flex', gap: '6px', overflowX: 'auto', paddingBottom: '2px' }}>
          {QUICK_BUYER_PROMPTS.map((prompt) => (
            <button
              key={prompt}
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => handleSendMessage(prompt)}
              disabled={loading}
              style={{ whiteSpace: 'nowrap', fontSize: '0.725rem', borderRadius: '16px', padding: '4px 10px' }}
            >
              <Sparkles size={11} color="#38bdf8" /> {prompt}
            </button>
          ))}
        </div>

        {/* Prompt Input Form */}
        <form
          onSubmit={(e) => {
            e.preventDefault();
            handleSendMessage();
          }}
          style={{
            display: 'flex',
            gap: '8px',
            background: '#FFFFFF',
            padding: '8px 12px',
            borderRadius: '10px',
            border: '1px solid var(--border-subtle)',
          }}
        >
          <input
            type="text"
            className="form-input"
            style={{ border: 'none', background: 'transparent', boxShadow: 'none', fontSize: '0.875rem' }}
            placeholder="Ask AI Buyer (e.g. 'I need running shoes under ₹3000')..."
            value={inputMessage}
            onChange={(e) => setInputMessage(e.target.value)}
            disabled={loading}
          />
          <button
            type="submit"
            className="btn btn-primary"
            disabled={loading || !inputMessage.trim()}
            style={{ padding: '6px 14px' }}
          >
            <Send size={15} />
          </button>
        </form>
      </div>

      {/* Right Pane: Checkout Preparation & Order Receipt */}
      <div style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>
        {/* Selection & Checkout Drawer */}
        <div
          className="glass-card"
          style={{
            padding: '20px',
            background: '#FFFFFF',
            borderColor: selectedProduct ? 'rgba(56, 189, 248, 0.4)' : 'var(--border-subtle)',
          }}
        >
          <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginBottom: '14px' }}>
            <ShoppingBag size={18} color="#38BDF8" />
            <h3 style={{ fontSize: '1rem', fontWeight: 700, color: 'var(--text-main)' }}>
              AI Buyer Order Preparation
            </h3>
          </div>

          {selectedProduct ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '14px' }}>
              <div
                style={{
                  padding: '12px',
                  borderRadius: '8px',
                  background: 'rgba(255, 255, 255, 0.02)',
                  border: '1px solid var(--border-subtle)',
                }}
              >
                <div style={{ fontSize: '0.75rem', color: 'var(--text-dim)', textTransform: 'uppercase' }}>
                  Target Product
                </div>
                <div style={{ fontSize: '1rem', fontWeight: 700, color: 'var(--text-main)', marginTop: '2px' }}>
                  {selectedProduct.name}
                </div>
                <div style={{ fontSize: '0.8rem', color: '#34d399', marginTop: '2px' }}>
                  ✓ Real-time status: {selectedProduct.availability} ({selectedProduct.stock_quantity} units available)
                </div>
              </div>

              {/* Pricing & Quantity */}
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px' }}>
                <div>
                  <div style={{ fontSize: '0.725rem', color: 'var(--text-dim)', textTransform: 'uppercase' }}>
                    Unit Price
                  </div>
                  <div className="mono" style={{ fontSize: '1rem', fontWeight: 700, color: '#38bdf8', marginTop: '2px' }}>
                    ₹{selectedProduct.price.toLocaleString()}
                  </div>
                </div>

                <div>
                  <div style={{ fontSize: '0.725rem', color: 'var(--text-dim)', textTransform: 'uppercase' }}>
                    Quantity
                  </div>
                  <select
                    className="form-input"
                    value={orderQuantity}
                    onChange={(e) => setOrderQuantity(Number(e.target.value))}
                    style={{ marginTop: '2px', padding: '4px 8px', fontSize: '0.85rem' }}
                    disabled={orderingLoading}
                  >
                    {[1, 2, 3, 4, 5].map((q) => (
                      <option key={q} value={q}>
                        {q} unit(s)
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              {authUser?.role === 'client' ? (
                <div style={{ fontSize: '0.8rem', color: 'var(--text-dim)' }}>
                  Ordering as: <strong style={{ color: '#34d399' }}>{authUser.name}</strong>
                </div>
              ) : (
                customers.length > 0 && (
                  <div>
                    <div style={{ fontSize: '0.725rem', color: 'var(--text-dim)', textTransform: 'uppercase' }}>
                      Customer
                    </div>
                    <select
                      className="form-input"
                      value={selectedCustomerId}
                      onChange={(e) => setSelectedCustomerId(Number(e.target.value))}
                      style={{ marginTop: '2px', padding: '4px 8px', fontSize: '0.85rem', width: '100%' }}
                      disabled={orderingLoading}
                    >
                      {customers.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name} (#{c.id})
                        </option>
                      ))}
                    </select>
                  </div>
                )
              )}

              <div
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  padding: '10px 12px',
                  borderRadius: '6px',
                  background: 'rgba(56, 189, 248, 0.08)',
                  border: '1px solid rgba(56, 189, 248, 0.2)',
                }}
              >
                <span style={{ fontSize: '0.85rem', fontWeight: 600, color: 'var(--text-main)' }}>
                  Total Order Amount:
                </span>
                <span className="mono" style={{ fontSize: '1.1rem', fontWeight: 800, color: '#38bdf8' }}>
                  ₹{(selectedProduct.price * orderQuantity).toLocaleString()}
                </span>
              </div>

              {/* Order Submission Button */}
              <button
                type="button"
                className="btn btn-primary"
                onClick={() => handleCreateOrder(selectedProduct)}
                disabled={orderingLoading || selectedProduct.stock_quantity < orderQuantity || selectedProduct.stock_quantity <= 0}
                style={{
                  gap: '6px',
                  padding: '10px',
                  background: 'linear-gradient(135deg, #0284C7 0%, #2563EB 100%)',
                  fontWeight: 700,
                }}
              >
                {orderingLoading ? <RefreshCw size={16} className="spinning" /> : <PackageCheck size={16} />}
                Create Order as AI Buyer
              </button>

              <div style={{ fontSize: '0.725rem', color: 'var(--text-dim)', textAlign: 'center' }}>
                Protected with automated Idempotency-Key & server-side pricing.
              </div>
            </div>
          ) : (
            <div style={{ textAlign: 'center', padding: '36px 12px', color: 'var(--text-dim)' }}>
              <Bot size={32} color="#6366F1" style={{ margin: '0 auto 10px', opacity: 0.6 }} />
              <div style={{ fontSize: '0.85rem', color: 'var(--text-muted)' }}>
                No product selected yet.
              </div>
              <div style={{ fontSize: '0.75rem', marginTop: '4px' }}>
                Search for products in the chat on the left and click <strong>Select</strong>.
              </div>
            </div>
          )}
        </div>

        {/* Order Notification / Receipt Card */}
        {orderNotice && (
          <div
            style={{
              padding: '10px 14px',
              borderRadius: '8px',
              fontSize: '0.8rem',
              background: orderNotice.type === 'success' ? 'rgba(16, 185, 129, 0.15)' : 'rgba(239, 68, 68, 0.15)',
              border: `1px solid ${orderNotice.type === 'success' ? 'rgba(16, 185, 129, 0.3)' : 'rgba(239, 68, 68, 0.3)'}`,
              color: orderNotice.type === 'success' ? '#6ee7b7' : '#fca5a5',
              display: 'flex',
              alignItems: 'center',
              gap: '6px',
            }}
          >
            {orderNotice.type === 'success' ? <CheckCircle2 size={16} /> : <AlertCircle size={16} />}
            <span>{orderNotice.message}</span>
          </div>
        )}

        {latestOrder && (
          <div
            className="glass-card"
            style={{
              padding: '18px',
              background: 'rgba(16, 185, 129, 0.04)',
              border: '1px solid rgba(16, 185, 129, 0.3)',
              display: 'flex',
              flexDirection: 'column',
              gap: '10px',
            }}
          >
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
              <span style={{ fontSize: '0.75rem', fontWeight: 800, color: '#34d399', textTransform: 'uppercase' }}>
                AI Order Receipt
              </span>
              <span className="mono" style={{ fontSize: '0.8rem', color: 'var(--text-dim)' }}>
                Order #{latestOrder.order_id}
              </span>
            </div>

            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '0.85rem' }}>
              <span style={{ color: 'var(--text-dim)' }}>Status:</span>
              <strong style={{ color: '#fbbf24' }}>{latestOrder.status}</strong>
            </div>

            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '0.85rem' }}>
              <span style={{ color: 'var(--text-dim)' }}>Total Amount:</span>
              <strong className="mono" style={{ color: 'var(--text-main)' }}>
                ₹{latestOrder.total_amount.toLocaleString()} {latestOrder.currency}
              </strong>
            </div>

            {/* Merchant-Approved Additional Product Offers */}
            {recommendedAddons.length > 0 && (
              <div
                style={{
                  marginTop: '6px',
                  padding: '12px',
                  borderRadius: '10px',
                  background: '#EFF6FF',
                  border: '1px solid #BFDBFE',
                  display: 'flex',
                  flexDirection: 'column',
                  gap: '8px',
                }}
              >
                <div style={{ fontSize: '0.75rem', fontWeight: 800, color: '#1D4ED8', display: 'flex', alignItems: 'center', gap: '6px' }}>
                  <Sparkles size={14} /> Recommended Add-On (Approved Merchant Campaign)
                </div>
                {recommendedAddons.map((addon) => {
                  const isAdded = addedAddonIds.includes(addon.product_id);
                  const isAdding = addingAddonId === addon.product_id;
                  return (
                    <div
                      key={addon.product_id}
                      style={{
                        display: 'flex',
                        justifyContent: 'space-between',
                        alignItems: 'center',
                        gap: '10px',
                        padding: '8px 10px',
                        borderRadius: '8px',
                        background: '#FFFFFF',
                        border: '1px solid #DBEAFE',
                      }}
                    >
                      <div style={{ minWidth: 0 }}>
                        <div style={{ fontSize: '0.825rem', fontWeight: 700, color: 'var(--text-main)' }}>
                          {addon.name}
                        </div>
                        <div style={{ fontSize: '0.725rem', color: '#059669', fontWeight: 600 }}>
                          {addon.discount_percentage}% OFF • ₹{addon.discounted_price.toLocaleString()}{' '}
                          <span style={{ color: 'var(--text-dim)', textDecoration: 'line-through', fontWeight: 400 }}>
                            ₹{addon.original_price.toLocaleString()}
                          </span>
                        </div>
                      </div>
                      <button
                        type="button"
                        className="btn btn-primary btn-sm"
                        disabled={isAdding}
                        onClick={() => (isAdded ? handleRemoveAddon(addon) : handleAddAddon(addon))}
                        style={{
                          padding: '5px 10px',
                          fontSize: '0.75rem',
                          background: isAdded ? '#DC2626' : '#2563EB',
                          whiteSpace: 'nowrap',
                        }}
                      >
                        {isAdding ? (isAdded ? 'Removing...' : 'Adding...') : isAdded ? 'Remove' : `+ Add (₹${addon.discounted_price})`}
                      </button>
                    </div>
                  );
                })}
              </div>
            )}

            {/* Phase 5: Gated Payment Intent & Razorpay Authorization Link */}
            {latestPaymentIntent ? (
              <div
                style={{
                  marginTop: '8px',
                  padding: '12px',
                  borderRadius: '10px',
                  background: '#DCFCE7',
                  border: '1px solid rgba(16, 185, 129, 0.4)',
                  display: 'flex',
                  flexDirection: 'column',
                  gap: '8px',
                }}
              >
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <div style={{ fontWeight: 700, display: 'flex', alignItems: 'center', gap: '5px', fontSize: '0.8rem', color: '#34d399' }}>
                    <Shield size={14} /> Gated Payment Proposal
                  </div>
                  <span
                    style={{
                      fontSize: '0.675rem',
                      fontWeight: 700,
                      padding: '2px 8px',
                      borderRadius: '12px',
                      background: 'rgba(245, 158, 11, 0.2)',
                      color: '#fbbf24',
                      border: '1px solid rgba(245, 158, 11, 0.3)',
                    }}
                  >
                    Risk: {latestPaymentIntent.risk_level}
                  </span>
                </div>

                <div style={{ fontSize: '0.75rem', color: 'var(--text-muted)', lineHeight: '1.4' }}>
                  {latestPaymentIntent.explainability || 'Payment is within bounded merchant limits and requires explicit approval.'}
                </div>

                <Link
                  to={`/payment-approval/${latestPaymentIntent.id}`}
                  className="btn btn-primary"
                  style={{
                    marginTop: '4px',
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'center',
                    gap: '6px',
                    padding: '8px 12px',
                    background: 'linear-gradient(135deg, #059669 0%, #10B981 100%)',
                    fontSize: '0.8rem',
                    fontWeight: 700,
                    textDecoration: 'none',
                    borderRadius: '8px',
                    color: '#ffffff',
                  }}
                >
                  <Lock size={14} />
                  Review &amp; Authorize Payment (₹{latestPaymentIntent.amount.toLocaleString()}) →
                </Link>
              </div>
            ) : (
              <div
                style={{
                  marginTop: '6px',
                  padding: '10px 12px',
                  borderRadius: '6px',
                  background: 'rgba(56, 189, 248, 0.08)',
                  border: '1px solid rgba(56, 189, 248, 0.2)',
                  fontSize: '0.775rem',
                  color: '#38bdf8',
                }}
              >
                <div style={{ fontWeight: 700, display: 'flex', alignItems: 'center', gap: '4px' }}>
                  <CreditCard size={12} /> Razorpay Test Mode Ready
                </div>
                <div style={{ marginTop: '2px', color: 'var(--text-muted)' }}>
                  Bounded payment intent will be generated automatically upon placing the order.
                </div>
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  );
};
