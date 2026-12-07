import React, { useState } from 'react';
import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import { Layout } from './components/Layout';
import { LoginPage } from './pages/LoginPage';
import { DashboardPage } from './pages/DashboardPage';
import { AiAssistantPage } from './pages/AiAssistantPage';
import { AiCommercePage } from './pages/AiCommercePage';
import { AiBuyerPage } from './pages/AiBuyerPage';
import { AgentCommerceDashboardPage } from './pages/AgentCommerceDashboardPage';
import { ProtocolInspectorPage } from './pages/ProtocolInspectorPage';
import { CommerceReadinessPage } from './pages/CommerceReadinessPage';
import { ApprovalsPage } from './pages/ApprovalsPage';
import { CampaignsPage } from './pages/CampaignsPage';
import { AuditPage } from './pages/AuditPage';
import { PaymentApprovalPage } from './pages/PaymentApprovalPage';
import { TransactionsPage } from './pages/TransactionsPage';
import { ProductsPage } from './pages/ProductsPage';
import { OrdersPage } from './pages/OrdersPage';
import { CustomersPage } from './pages/CustomersPage';
import { AuthUser, Merchant } from './types';

const AUTH_STORAGE_KEY = 'vendex_auth_user';

export const App: React.FC = () => {
  const [currentMerchant, setCurrentMerchant] = useState<Merchant | null>(null);
  const [authUser, setAuthUser] = useState<AuthUser | null>(() => {
    try {
      const saved = localStorage.getItem(AUTH_STORAGE_KEY);
      return saved ? (JSON.parse(saved) as AuthUser) : null;
    } catch {
      return null;
    }
  });

  const handleLoginSuccess = (user: AuthUser) => {
    localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(user));
    setAuthUser(user);
    setCurrentMerchant(null);
  };

  const handleLogout = () => {
    localStorage.removeItem(AUTH_STORAGE_KEY);
    setAuthUser(null);
    setCurrentMerchant(null);
  };

  if (!authUser) {
    return <LoginPage onLoginSuccess={handleLoginSuccess} />;
  }

  return (
    <BrowserRouter>
      <Routes>
        <Route
          element={
            <Layout
              authUser={authUser}
              onLogout={handleLogout}
              currentMerchant={currentMerchant}
              onSelectMerchant={setCurrentMerchant}
            />
          }
        >
          {authUser.role === 'client' ? (
            <>
              <Route path="/" element={<Navigate to="/ai-buyer" replace />} />
              <Route
                path="/ai-buyer"
                element={
                  <AiBuyerPage
                    currentMerchant={currentMerchant}
                    onSelectMerchant={setCurrentMerchant}
                    authUser={authUser}
                  />
                }
              />
              <Route
                path="/payment-approval/:id"
                element={<PaymentApprovalPage />}
              />
              <Route
                path="/orders"
                element={<OrdersPage currentMerchant={currentMerchant} authUser={authUser} />}
              />
              <Route
                path="/transactions"
                element={<TransactionsPage authUser={authUser} />}
              />
              <Route path="*" element={<Navigate to="/ai-buyer" replace />} />
            </>
          ) : (
            <>
              <Route path="/" element={<Navigate to="/dashboard" replace />} />
              <Route
                path="/dashboard"
                element={<DashboardPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/agent-commerce"
                element={<AgentCommerceDashboardPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/agent-commerce/inspector"
                element={<ProtocolInspectorPage />}
              />
              <Route
                path="/agent-commerce/readiness"
                element={<CommerceReadinessPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/ai-assistant"
                element={<AiAssistantPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/ai-commerce"
                element={<AiCommercePage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/approvals"
                element={<ApprovalsPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/payment-approval/:id"
                element={<PaymentApprovalPage />}
              />
              <Route
                path="/transactions"
                element={<TransactionsPage authUser={authUser} />}
              />
              <Route
                path="/campaigns"
                element={<CampaignsPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/audit"
                element={<AuditPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/products"
                element={<ProductsPage currentMerchant={currentMerchant} />}
              />
              <Route
                path="/orders"
                element={<OrdersPage currentMerchant={currentMerchant} authUser={authUser} />}
              />
              <Route path="/customers" element={<CustomersPage />} />
              <Route path="*" element={<Navigate to="/dashboard" replace />} />
            </>
          )}
        </Route>
      </Routes>
    </BrowserRouter>
  );
};

export default App;
