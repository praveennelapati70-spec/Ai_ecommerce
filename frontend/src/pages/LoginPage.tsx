import React, { useState } from 'react';
import { Store, ShoppingCart, LogIn, UserPlus, Sparkles } from 'lucide-react';
import { AuthUser } from '../types';
import { authService } from '../services/authService';

interface LoginPageProps {
  onLoginSuccess: (user: AuthUser) => void;
}

export const LoginPage: React.FC<LoginPageProps> = ({ onLoginSuccess }) => {
  const [role, setRole] = useState<'client' | 'merchant'>('client');
  const [mode, setMode] = useState<'login' | 'register'>('login');
  const [name, setName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      const res =
        mode === 'login'
          ? await authService.login(email, password, role)
          : await authService.register({ name, email, password, role });
      onLoginSuccess(res.user);
    } catch (err: any) {
      setError(err?.message || 'Authentication failed. Please check your credentials.');
    } finally {
      setLoading(false);
    }
  };

  return (
    <div
      style={{
        minHeight: '100vh',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        padding: '24px',
        background: 'radial-gradient(circle at top, rgba(99, 102, 241, 0.16), transparent 55%), var(--bg-main)',
      }}
    >
      <div className="glass-card" style={{ width: '100%', maxWidth: '460px', padding: '28px' }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: '12px', marginBottom: '20px' }}>
          <div className="brand-icon" style={{ width: '42px', height: '42px' }}>
            <Sparkles size={22} />
          </div>
          <div>
            <h1 style={{ fontSize: '1.3rem', fontWeight: 800, color: 'var(--text-main)' }}>Vendex AI</h1>
            <p style={{ fontSize: '0.82rem', color: 'var(--text-dim)' }}>
              Agentic Commerce Platform — Client &amp; Merchant Portal
            </p>
          </div>
        </div>

        {/* Role Tabs */}
        <div
          style={{
            display: 'grid',
            gridTemplateColumns: '1fr 1fr',
            gap: '8px',
            marginBottom: '16px',
            background: 'rgba(255,255,255,0.03)',
            padding: '4px',
            borderRadius: '10px',
            border: '1px solid var(--border-subtle)',
          }}
        >
          <button
            type="button"
            className={`btn ${role === 'client' ? 'btn-primary' : 'btn-secondary'}`}
            style={{ justifyContent: 'center', gap: '8px' }}
            onClick={() => {
              setRole('client');
              setError(null);
            }}
          >
            <ShoppingCart size={16} />
            Client (Buyer)
          </button>
          <button
            type="button"
            className={`btn ${role === 'merchant' ? 'btn-primary' : 'btn-secondary'}`}
            style={{ justifyContent: 'center', gap: '8px' }}
            onClick={() => {
              setRole('merchant');
              setError(null);
            }}
          >
            <Store size={16} />
            Merchant (Admin)
          </button>
        </div>

        {/* Mode Toggle */}
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '16px' }}>
          <h2 style={{ fontSize: '1.05rem', fontWeight: 700, color: 'var(--text-main)' }}>
            {mode === 'login'
              ? `Sign In as ${role === 'client' ? 'Client' : 'Merchant'}`
              : `Register New ${role === 'client' ? 'Client' : 'Merchant'}`}
          </h2>
          <button
            type="button"
            className="btn btn-secondary"
            style={{ fontSize: '0.78rem', padding: '5px 10px' }}
            onClick={() => {
              setMode(mode === 'login' ? 'register' : 'login');
              setError(null);
            }}
          >
            {mode === 'login' ? 'Create Account' : 'Back to Sign In'}
          </button>
        </div>

        {error && (
          <div className="alert-box alert-error" style={{ marginBottom: '14px' }}>
            {error}
          </div>
        )}

        <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '12px' }}>
          {mode === 'register' && (
            <div className="form-group" style={{ marginBottom: 0 }}>
              <label className="form-label">
                {role === 'client' ? 'Full Name *' : 'Merchant / Store Name *'}
              </label>
              <input
                type="text"
                className="form-input"
                placeholder={role === 'client' ? 'e.g., Priya Nair' : 'e.g., Apex Sports'}
                value={name}
                onChange={(e) => setName(e.target.value)}
                required
              />
            </div>
          )}

          <div className="form-group" style={{ marginBottom: 0 }}>
            <label className="form-label">Email Address *</label>
            <input
              type="email"
              className="form-input"
              placeholder={role === 'client' ? 'client@example.com' : 'merchant@example.com'}
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              required
            />
          </div>

          <div className="form-group" style={{ marginBottom: 0 }}>
            <label className="form-label">Password *</label>
            <input
              type="password"
              className="form-input"
              placeholder="Enter password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              required
            />
          </div>

          <button type="submit" className="btn btn-primary" disabled={loading} style={{ justifyContent: 'center', marginTop: '4px' }}>
            {mode === 'login' ? <LogIn size={16} /> : <UserPlus size={16} />}
            {loading
              ? 'Please wait...'
              : mode === 'login'
              ? `Sign In to ${role === 'client' ? 'AI Buyer Portal' : 'Merchant Hub'}`
              : `Register & Enter ${role === 'client' ? 'AI Buyer Portal' : 'Merchant Hub'}`}
          </button>
        </form>

        {mode === 'register' && role === 'client' && (
          <p style={{ fontSize: '0.76rem', color: 'var(--text-dim)', marginTop: '10px', textAlign: 'center' }}>
            New client accounts are automatically added to the Merchant&apos;s Customer Directory.
          </p>
        )}

        {mode === 'login' && (
          <div
            style={{
              marginTop: '16px',
              paddingTop: '12px',
              borderTop: '1px solid var(--border-subtle)',
              fontSize: '0.76rem',
              color: 'var(--text-dim)',
              textAlign: 'center',
              lineHeight: '1.5',
            }}
          >
            First time on the live link? Click <strong>Create Account</strong> above, or use:{' '}
            <span className="mono" style={{ color: 'var(--text-muted)' }}>
              {role === 'client' ? 'client@vendex.ai / client123' : 'merchant@vendex.ai / merchant123'}
            </span>
          </div>
        )}
      </div>
    </div>
  );
};
