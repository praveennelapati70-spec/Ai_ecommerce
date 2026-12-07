import { request } from './api';
import { AIOrderResponse, BuyerChatResponse, BuyerSimulationResponse, PaymentIntent } from '../types';

export const buyerService = {
  chat: (
    merchantId: number,
    message: string,
    allStores: boolean = false,
    sourceMode: 'both' | 'merchants' | 'external' = 'both'
  ): Promise<BuyerChatResponse> => {
    return request<BuyerChatResponse>('/buyer/chat', {
      method: 'POST',
      body: JSON.stringify({
        merchant_id: merchantId,
        message,
        all_stores: allStores,
        source_mode: sourceMode,
      }),
    });
  },

  simulateOrder: (
    merchantId: number,
    productId: number,
    quantity: number = 1,
    idempotencyKey?: string,
    customerId?: number
  ): Promise<BuyerSimulationResponse> => {
    return request<BuyerSimulationResponse>('/buyer/simulate-order', {
      method: 'POST',
      body: JSON.stringify({
        merchant_id: merchantId,
        product_id: productId,
        quantity,
        idempotency_key: idempotencyKey,
        customer_id: customerId,
      }),
    });
  },

  addAddon: (payload: {
    merchant_id: number;
    order_id: number;
    payment_intent_id?: number;
    product_id: number;
    discount_percentage: number;
    campaign_id?: number;
  }): Promise<{
    success: boolean;
    order: AIOrderResponse;
    payment_intent?: PaymentIntent | null;
    added_item: { product_id: number; name: string; original_price: number; discounted_price: number; discount_percentage: number };
  }> => {
    return request('/buyer/add-addon', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  removeAddon: (payload: {
    merchant_id: number;
    order_id: number;
    payment_intent_id?: number;
    product_id: number;
  }): Promise<{
    success: boolean;
    removed_product_id: number;
    order: AIOrderResponse;
    payment_intent?: PaymentIntent | null;
  }> => {
    return request('/buyer/remove-addon', {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },
};
