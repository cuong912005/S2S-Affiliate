import { fraudHttpClient } from './httpClient'

export type FraudDecision = 'Valid' | 'Suspicious'
export type FraudRuleStatus = 'Draft' | 'Testing' | 'Active' | 'Disabled' | 'Archived'

export type FraudEvaluationRequest = {
  objectType: string
  objectId: string
  campaignId?: string | null
  publisherId?: string | null
  ipAddress?: string | null
  userAgent?: string | null
  orderAmount?: number | null
  occurredAt: string
  metadata?: Record<string, string> | null
}

export type FraudEvaluationResponse = {
  decision: FraudDecision
  riskScore: number
  matchedRules: string[]
  reason?: string | null
}

export type FraudRuleSnapshot = {
  ruleId: string
  name: string
  conditionExpression: string
  action: string
  riskScore: number
  status: FraudRuleStatus
  priority: number
}

export const fraudApi = {
  async health() {
    const response = await fraudHttpClient.get<{ status: string }>('/health')
    return response.data
  },

  async evaluate(request: FraudEvaluationRequest) {
    const response = await fraudHttpClient.post<FraudEvaluationResponse>('/api/v1/fraud/evaluate', request)
    return response.data
  },

  async getRules() {
    const response = await fraudHttpClient.get<FraudRuleSnapshot[]>('/api/v1/fraud/rules')
    return response.data
  },
}
