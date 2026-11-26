import type { ApiResponse } from "@/types/api";
import type { FinancialEntitlement, FinancialEntitlementSelection } from "@/types/retirement";

import api from "./axios";

export type FinancialEntitlementDto = FinancialEntitlement;

export interface EndEntitlementRequest {
    endDate: string;
}

export const financialEntitlementsApi = {
    getByRetiree: (retireeId: number) => 
        api.get<ApiResponse<FinancialEntitlementDto[]>>(`/financial-entitlements/by-retiree/${retireeId}`).then(r => r.data),
    
    search: (query: string) => 
        api.get<ApiResponse<FinancialEntitlementDto[]>>("/financial-entitlements/search", { params: { q: query } }).then(r => r.data),
    
    getActive: (retireeId: number) => 
        api.get<ApiResponse<FinancialEntitlementSelection>>(`/financial-entitlements/active/${retireeId}`).then(r => r.data),
    
    getById: (id: number) => 
        api.get<ApiResponse<FinancialEntitlementDto>>(`/financial-entitlements/${id}`).then(r => r.data),
    
    
    end: (id: number, request: EndEntitlementRequest) => 
        api.put<ApiResponse<boolean>>(`/financial-entitlements/${id}/end`, request).then(r => r.data),
};
