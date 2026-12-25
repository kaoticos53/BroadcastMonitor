import { useState, type FormEvent } from 'react';
import { apiClient, setAuthToken } from '../../services/apiClient';
import type { LoginResponse } from '../../types/broadcast';

interface LoginModalProps {
  open: boolean;
  onAuthenticated: (login: LoginResponse) => void;
  onClose?: () => void;
}

export function LoginModal({ open, onAuthenticated, onClose }: LoginModalProps) {
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (!open) return null;

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setSubmitting(true);
    setError(null);
    try {
      const response = await apiClient.login(username.trim(), password);
      setAuthToken(response.token);
      setPassword('');
      onAuthenticated(response);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label="Sign in">
      <div className="modal-card login-modal-card">
        <div className="panel-header">
          <div>
            <h2>Sign In to BroadcastMonitor</h2>
            <p className="panel-subtitle">Authentication is enabled for this server</p>
          </div>
          {onClose && (
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
              Close
            </button>
          )}
        </div>

        {error && <p className="inline-error">{error}</p>}

        <form className="device-form" onSubmit={(e) => void handleSubmit(e)}>
          <label>
            Username
            <input
              required
              autoFocus
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              placeholder="operator"
            />
          </label>
          <label>
            Password
            <input
              required
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              placeholder="••••••••"
            />
          </label>
          <button type="submit" className="btn btn-primary" disabled={submitting}>
            {submitting ? 'Signing in…' : 'Sign In'}
          </button>
        </form>
      </div>
    </div>
  );
}
