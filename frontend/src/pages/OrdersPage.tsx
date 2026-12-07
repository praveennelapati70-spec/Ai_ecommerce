import React, { useEffect, useState } from 'react';
import { Eye, RefreshCw, Filter } from 'lucide-react';
import { AuthUser, Customer, Merchant, Order, OrderStatus, Product } from '../types';
import { orderService } from '../services/orderService';
import { productService } from '../services/productService';
import { customerService } from '../services/customerService';
import { OrderStatusBadge } from '../components/Badge';
import { OrderDetailsModal } from '../components/OrderDetailsModal';

interface OrdersPageProps {
  currentMerchant: Merchant | null;
  authUser?: AuthUser | null;
}

export const OrdersPage: React.FC<OrdersPageProps> = ({ currentMerchant, authUser }) => {
  const [orders, setOrders] = useState<Order[]>([]);
  const [products, setProducts] = useState<Product[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [loading, setLoading] = useState(true);
  const [selectedStatus, setSelectedStatus] = useState<string>('');

  // Modals state
  const [viewingOrder, setViewingOrder] = useState<Order | null>(null);

  const fetchOrders = async (silent: boolean = false) => {
    if (authUser?.role !== 'client' && !currentMerchant) return;
    try {
      if (!silent) setLoading(true);
      const filters: any =
        authUser?.role === 'client' && authUser.customer_id
          ? { customer_id: authUser.customer_id }
          : { merchant_id: currentMerchant?.id };
      if (selectedStatus) filters.status = selectedStatus as OrderStatus;

      const [ordData, prodData, custData] = await Promise.all([
        orderService.getOrders(filters),
        currentMerchant
          ? productService.getProducts({ merchant_id: currentMerchant.id, is_active: true })
          : Promise.resolve([]),
        customerService.getCustomers(),
      ]);

      const visibleOrders = ordData.filter((o) => {
        if (authUser?.role === 'client' && authUser.customer_id) {
          return o.customer_id === authUser.customer_id;
        }
        return true;
      });
      setOrders(visibleOrders);
      setProducts(prodData);
      setCustomers(custData);
    } catch (err) {
      console.error('Failed to load orders:', err);
    } finally {
      if (!silent) setLoading(false);
    }
  };

  useEffect(() => {
    fetchOrders();
    const timer = setInterval(() => fetchOrders(true), 5000);
    return () => clearInterval(timer);
  }, [currentMerchant, selectedStatus, authUser?.id]);

  const handleStatusChange = async (orderId: number, newStatus: OrderStatus) => {
    try {
      const updated = await orderService.updateOrderStatus(orderId, newStatus);
      setViewingOrder(updated);
      await fetchOrders();
    } catch (err: any) {
      alert(err.message || 'Failed to update status.');
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '20px' }}>
      {/* Action and Filter Bar */}
      <div className="filter-bar">
        <div style={{ display: 'flex', alignItems: 'center', gap: '12px' }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: '6px', color: 'var(--text-dim)', fontSize: '0.875rem' }}>
            <Filter size={16} /> Filter Status:
          </div>
          <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
            {(authUser?.role === 'client'
              ? ['', 'CONFIRMED', 'SHIPPED', 'DELIVERED', 'PAID', 'CANCELLED']
              : ['', 'PENDING', 'CONFIRMED', 'SHIPPED', 'DELIVERED', 'PAID', 'CANCELLED', 'FAILED']
            ).map((st) => (
              <button
                key={st}
                type="button"
                className={`btn btn-sm ${selectedStatus === st ? 'btn-primary' : 'btn-secondary'}`}
                onClick={() => setSelectedStatus(st)}
              >
                {st === '' ? 'All Orders' : st}
              </button>
            ))}
          </div>
        </div>

        <div className="filter-actions">
          <button
            type="button"
            className="btn btn-secondary"
            onClick={() => fetchOrders()}
            title="Refresh orders"
          >
            <RefreshCw size={16} />
          </button>
        </div>
      </div>

      {/* Orders Table */}
      <div className="glass-card" style={{ padding: 0, overflow: 'hidden' }}>
        <div className="table-container" style={{ border: 'none', borderRadius: 0 }}>
          <table className="data-table">
            <thead>
              <tr>
                <th>Order ID</th>
                <th>Customer</th>
                <th>Items Summary</th>
                <th>Order Total</th>
                <th>Status</th>
                <th>Created At</th>
                <th style={{ textAlign: 'right' }}>Details</th>
              </tr>
            </thead>
            <tbody>
              {loading ? (
                <tr>
                  <td colSpan={7} style={{ textAlign: 'center', padding: '40px' }}>
                    Loading store orders...
                  </td>
                </tr>
              ) : orders.length === 0 ? (
                <tr>
                  <td colSpan={7} style={{ textAlign: 'center', padding: '40px' }}>
                    No orders matching the selected filter.
                  </td>
                </tr>
              ) : (
                orders.map((ord) => {
                  const itemCount = ord.items.reduce((sum, i) => sum + i.quantity, 0);
                  const itemsPreview = ord.items
                    .map((i) => {
                      const prodName =
                        (i as any).product_name ||
                        (i as any).name ||
                        i.product?.name ||
                        products.find((p) => p.id === i.product_id)?.name ||
                        `Product #${i.product_id}`;
                      return `${prodName} (${i.quantity} ${i.quantity === 1 ? 'unit' : 'units'})`;
                    })
                    .join(', ');
                  const custName =
                    (authUser?.role === 'client' ? authUser.name : null) ||
                    (ord as any).customer_name ||
                    ord.customer?.name ||
                    customers.find((c) => c.id === ord.customer_id)?.name ||
                    `Customer #${ord.customer_id}`;
                  const custEmail =
                    (authUser?.role === 'client' ? authUser.email : null) ||
                    (ord as any).customer_email ||
                    ord.customer?.email ||
                    customers.find((c) => c.id === ord.customer_id)?.email ||
                    '';

                  return (
                    <tr
                      key={ord.id}
                      onClick={() => setViewingOrder(ord)}
                      style={{ cursor: 'pointer' }}
                    >
                      <td>
                        <span className="mono cell-highlight" style={{ color: '#818cf8' }}>
                          #{ord.id}
                        </span>
                        {authUser?.role === 'client' && (ord as any).merchant_name && (
                          <div style={{ fontSize: '0.72rem', color: 'var(--text-dim)' }}>
                            Store: {(ord as any).merchant_name}
                          </div>
                        )}
                      </td>
                      <td>
                        <div className="cell-highlight">{custName}</div>
                        {custEmail && (
                          <div style={{ fontSize: '0.75rem', color: 'var(--text-dim)' }}>
                            {custEmail}
                          </div>
                        )}
                      </td>
                      <td>
                        <div
                          style={{
                            fontSize: '0.825rem',
                            color: 'var(--text-muted)',
                            maxWidth: '260px',
                            whiteSpace: 'nowrap',
                            overflow: 'hidden',
                            textOverflow: 'ellipsis',
                          }}
                          title={itemsPreview}
                        >
                          <span style={{ fontWeight: 600, color: 'var(--text-main)' }}>
                            {itemCount} {itemCount === 1 ? 'item' : 'items'}:
                          </span>{' '}
                          {itemsPreview}
                        </div>
                      </td>
                      <td className="mono" style={{ fontWeight: 700, color: 'var(--text-main)' }}>
                        ₹{ord.total_amount.toLocaleString()}
                      </td>
                      <td>
                        <OrderStatusBadge status={ord.status} />
                      </td>
                      <td style={{ fontSize: '0.8rem' }}>
                        {new Date(ord.created_at).toLocaleString('en-IN', {
                          month: 'short',
                          day: 'numeric',
                          hour: '2-digit',
                          minute: '2-digit',
                        })}
                      </td>
                      <td style={{ textAlign: 'right' }}>
                        <button
                          type="button"
                          className="btn btn-secondary btn-sm"
                          onClick={(e) => {
                            e.stopPropagation();
                            setViewingOrder(ord);
                          }}
                          title="View order breakdown"
                        >
                          <Eye size={14} /> View
                        </button>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </div>

      {/* Order Details Modal */}
      <OrderDetailsModal
        isOpen={!!viewingOrder}
        onClose={() => setViewingOrder(null)}
        order={viewingOrder}
        onStatusChange={handleStatusChange}
        isClient={authUser?.role === 'client'}
        clientName={authUser?.name}
        clientEmail={authUser?.email}
      />
    </div>
  );
};
