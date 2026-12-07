import React, { useEffect, useState } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router-dom';
import {
  LayoutDashboard,
  Package,
  ShoppingBag,
  Users,
  Store,
  Bot,
  ShieldCheck,
  Megaphone,
  History,
  Globe,
  ShoppingCart,
  CreditCard,
  Sliders,
  Cpu,
  Sparkles,
  LogOut,
  UserCheck,
} from 'lucide-react';
import { AuthUser, Merchant } from '../types';
import { merchantService } from '../services/merchantService';
import { approvalService } from '../services/approvalService';

interface LayoutProps {
  authUser: AuthUser;
  onLogout: () => void;
  currentMerchant: Merchant | null;
  onSelectMerchant: (merchant: Merchant) => void;
}

export const Layout: React.FC<LayoutProps> = ({
  authUser,
  onLogout,
  currentMerchant,
  onSelectMerchant,
}) => {
  const location = useLocation();
  const [pendingApprovalsCount, setPendingApprovalsCount] = useState<number>(0);

  useEffect(() => {
    // If no merchant selected, load merchants and pick user's merchant or first active merchant
    if (!currentMerchant) {
      merchantService
        .getMerchants()
        .then((merchants) => {
          if (merchants.length > 0) {
            const savedId = Number(localStorage.getItem('vendex_selected_merchant_id') || 0);
            const matched = authUser.merchant_id
              ? merchants.find((m) => m.id === authUser.merchant_id)
              : savedId
              ? merchants.find((m) => m.id === savedId)
              : undefined;
            const chosen = matched || merchants[0];
            if (authUser.merchant_id) {
              localStorage.setItem('vendex_selected_merchant_id', String(chosen.id));
            }
            onSelectMerchant(chosen);
          }
        })
        .catch(console.error);
    } else if (authUser.role === 'merchant') {
      // Poll pending approvals for merchant
      approvalService
        .getApprovals({ merchant_id: currentMerchant.id, status: 'PENDING' })
        .then((apprs) => setPendingApprovalsCount(apprs.length))
        .catch(() => setPendingApprovalsCount(0));
    }
  }, [currentMerchant, onSelectMerchant, location.pathname, authUser]);

  const getPageTitle = () => {
    switch (location.pathname) {
      case '/dashboard':
        return 'Executive Overview';
      case '/agent-commerce':
        return 'Agent-to-Agent Commerce Hub';
      case '/agent-commerce/inspector':
        return 'Protocol Inspector & Debugger';
      case '/agent-commerce/readiness':
        return 'AI Commerce Readiness Score';
      case '/ai-assistant':
        return 'Merchant AI Assistant';
      case '/ai-commerce':
        return 'AI Commerce Readiness & Manifest';
      case '/ai-buyer':
        return 'Simulated AI Buyer Simulator';
      case '/approvals':
        return 'Approvals & Governance Queue';
      case '/campaigns':
        return 'Campaigns & Active Promotions';
      case '/audit':
        return 'Audit Trail & Execution Ledger';
      case '/products':
        return 'Product Catalog & Inventory';
      case '/orders':
        return 'Orders & Transactions';
      case '/transactions':
        return 'Transaction Ledger & Payments';
      case '/customers':
        return 'Customer Directory';
      default:
        if (location.pathname.startsWith('/payment-approval')) {
          return 'Payment Approval Gate';
        }
        return 'Merchant Dashboard';
    }
  };

  return (
    <div className="app-container">
      {/* Sidebar Navigation */}
      <aside className="sidebar">
        <div className="sidebar-header">
          <div className="brand-icon">
            <Store size={20} />
          </div>
          <div className="brand-info">
            <h1>Vendex AI</h1>
            <span>{authUser.role === 'client' ? 'Client Buyer Portal' : 'AI Merchant Hub'}</span>
          </div>
        </div>

        {authUser.role === 'client' ? (
          <nav className="nav-section">
            <div className="nav-heading">Client Shopping</div>
            <NavLink
              to="/ai-buyer"
              className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
            >
              <ShoppingCart size={18} color="#15803D" />
              <span>AI Buyer Simulator</span>
            </NavLink>
            <NavLink
              to="/orders"
              className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
            >
              <ShoppingBag size={18} />
              <span>My Orders</span>
            </NavLink>
            <NavLink
              to="/transactions"
              className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
            >
              <CreditCard size={18} color="#15803D" />
              <span>My Transactions</span>
            </NavLink>
          </nav>
        ) : (
          <nav className="nav-section">
          <div className="nav-heading">1. Store Setup &amp; Core</div>
          <NavLink
            to="/dashboard"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <LayoutDashboard size={17} />
            <span>Dashboard</span>
          </NavLink>
          <NavLink
            to="/products"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Package size={18} />
            <span>Products</span>
          </NavLink>
          <NavLink
            to="/customers"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Users size={18} />
            <span>Customers</span>
          </NavLink>

          <div className="nav-heading" style={{ marginTop: '14px' }}>
            2. AI Growth &amp; Governance
          </div>
          <NavLink
            to="/ai-assistant"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Bot size={18} color="#818CF8" />
            <span>AI Growth Agent</span>
          </NavLink>
          <NavLink
            to="/approvals"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <ShieldCheck size={18} color="#F59E0B" />
            <span>Approvals</span>
            {pendingApprovalsCount > 0 && (
              <span
                style={{
                  marginLeft: 'auto',
                  fontSize: '0.7rem',
                  fontWeight: 800,
                  padding: '2px 7px',
                  borderRadius: '10px',
                  background: '#FEF3C7',
                  color: '#B45309',
                  border: '1px solid #FDE68A',
                }}
              >
                {pendingApprovalsCount}
              </span>
            )}
          </NavLink>
          <NavLink
            to="/campaigns"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Megaphone size={18} color="#38BDF8" />
            <span>Campaigns</span>
          </NavLink>

          <div className="nav-heading" style={{ marginTop: '14px' }}>
            3. AI Readiness &amp; Protocol
          </div>
          <NavLink
            to="/ai-commerce"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Globe size={18} color="#38BDF8" />
            <span>AI Readiness</span>
          </NavLink>
          <NavLink
            to="/agent-commerce/readiness"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Sparkles size={18} color="#F59E0B" />
            <span>Commerce Readiness</span>
          </NavLink>
          <NavLink
            to="/agent-commerce"
            end
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Cpu size={18} color="#818CF8" />
            <span>Agent Commerce Hub</span>
          </NavLink>
          <NavLink
            to="/agent-commerce/inspector"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <Sliders size={18} color="#38BDF8" />
            <span>Protocol Inspector</span>
          </NavLink>

          <div className="nav-heading" style={{ marginTop: '14px' }}>
            4. Orders, Payments &amp; Audit
          </div>
          <NavLink
            to="/orders"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <ShoppingBag size={18} />
            <span>Orders</span>
          </NavLink>
          <NavLink
            to="/transactions"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <CreditCard size={18} color="#15803D" />
            <span>Transactions</span>
          </NavLink>
          <NavLink
            to="/audit"
            className={({ isActive }) => `nav-link ${isActive ? 'active' : ''}`}
          >
            <History size={18} color="#7C3AED" />
            <span>Audit Trail</span>
          </NavLink>
        </nav>
        )}
      </aside>

      {/* Main Content Area */}
      <div className="main-wrapper">
        <header className="top-header" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <div className="header-left">
            <h2 className="page-title">{getPageTitle()}</h2>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <span
              className="badge-tag"
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                gap: '6px',
                background: authUser.role === 'client' ? 'rgba(52, 211, 153, 0.14)' : 'rgba(99, 102, 241, 0.14)',
                color: authUser.role === 'client' ? '#34d399' : '#818cf8',
                padding: '6px 10px',
              }}
            >
              <UserCheck size={14} />
              {authUser.name} ({authUser.role === 'client' ? 'Client' : 'Merchant'})
            </span>
            <button
              type="button"
              className="btn btn-secondary"
              style={{ padding: '6px 10px', fontSize: '0.8rem', gap: '6px' }}
              onClick={onLogout}
              title="Sign Out"
            >
              <LogOut size={14} />
              Sign Out
            </button>
          </div>
        </header>

        <main className="content-body">
          <Outlet />
        </main>
      </div>
    </div>
  );
};
