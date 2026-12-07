import { request } from './api';
import { AuthUser } from '../types';

export interface AuthResponse {
  user: AuthUser;
}

export const authService = {
  login: (email: string, password: string, role?: 'merchant' | 'client'): Promise<AuthResponse> => {
    return request<AuthResponse>('/auth/login', {
      method: 'POST',
      body: JSON.stringify({ email, password, role }),
    });
  },

  register: (data: {
    name: string;
    email: string;
    password: string;
    role: 'merchant' | 'client';
    description?: string;
  }): Promise<AuthResponse> => {
    return request<AuthResponse>('/auth/register', {
      method: 'POST',
      body: JSON.stringify(data),
    });
  },
};
