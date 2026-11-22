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
  reasonCodes: string[]
  ruleScore?: number | null
  modelScore?: number | null
  mlProbability?: number | null
  modelVersion?: string | null
  decisionAction: 'Allow' | 'Review' | 'BlockRecommended'
  policyVersion?: number | null
  scoringMode?: string | null
  inferenceMs?: number | null
}

export type FraudModelStatus = 'Candidate' | 'Shadow' | 'Canary' | 'Active' | 'Retired' | 'Rejected'

export type FraudModelVersion = {
  modelId: string
  name: string
  objectType: 'Conversion'
  version: string
  datasetScope: 'poc-external' | 'affiliate-domain'
  status: FraudModelStatus
  featureSchemaVersion: string
  positiveCount: number
  negativeCount: number
  metrics: Record<string, unknown>
  createdAt: string
  activatedAt?: string | null
}

export type FraudDecisionPolicy = {
  policyId: string
  version: number
  status: string
  reviewThreshold: number
  blockThreshold: number
  canaryPercentage: number
  autoActionEnabled: boolean
  killSwitchEnabled: boolean
  maxAutoActionsPerHour: number
  createdAt: string
}

export type FraudDashboard = {
  evaluations24h: number
  suspicious24h: number
  suspiciousRate24h: number
  averageScore24h: number
  p95Score24h: number
  reviewsByStatus: Record<string, number>
  predictionsByModel: Record<string, number>
  overdueReviews: number
  pendingAlerts: number
  latestDrift?: { psi: number; severity: string; windowTo: string } | null
}

export type FraudRuleSnapshot = {
  ruleId: string
  name: string
  conditionExpression: string
  action: string
  riskScore: number
  status: FraudRuleStatus
  priority: number
  version: number
}

export type FraudReviewStatus = 'Open' | 'Assigned' | 'Escalated' | 'Resolved'
export type FraudReviewResolution = 'Valid' | 'Fraud' | 'Inconclusive'

export type FraudReviewCase = {
  reviewId: string
  evaluationId: string
  objectType: string
  objectId: string
  riskScore: number
  priority: 'Low' | 'Medium' | 'High' | 'Critical'
  status: FraudReviewStatus
  assigneeId?: string | null
  dueAt: string
  resolution?: FraudReviewResolution | null
  note?: string | null
  evidence?: Record<string, unknown> | null
  createdAt: string
  updatedAt?: string | null
  resolvedAt?: string | null
}

export type FraudReviewUpdateRequest = {
  status: Exclude<FraudReviewStatus, 'Open'>
  assigneeId?: string | null
  resolution?: FraudReviewResolution | null
  note?: string | null
}

export type FraudAlert = {
  alertId: string
  evaluationId: string
  severity: 'High' | 'Critical'
  status: 'Pending' | 'Delivered' | 'Failed' | 'Acknowledged'
  adapter: string
  payload: Record<string, unknown>
  attempts: number
  createdAt: string
}

export type FraudReviewApplication = { commandId: string; resolution: string; action: string; applicationStatus: 'Pending' | 'Applied' | 'Conflict' | 'ManualAction' | 'Rejected'; deliveryStatus: string; resultCode?: string }

// Quyết định review và trạng thái áp dụng tại Core là hai kết quả riêng cần theo dõi độc lập.
export const fraudApi = {
  async resolveReview(id: string, request: { resolution: FraudReviewResolution; action: 'RecordOnly' | 'Reopen'; expectedUpdatedAt: string; expectedConversionVersion?: string; idempotencyKey: string; note: string }) {
    return (await fraudHttpClient.post<FraudReviewApplication>(`/api/v1/fraud/reviews/${id}/resolve`, request)).data
  },
  async getReviewApplication(id: string) {
    return (await fraudHttpClient.get<FraudReviewApplication>(`/api/v1/fraud/reviews/${id}/application`)).data
  },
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

  async getReviews(status?: FraudReviewStatus) {
    const response = await fraudHttpClient.get<FraudReviewCase[]>('/api/v1/fraud/reviews', {
      params: status ? { status } : undefined,
    })
    return response.data
  },

  async updateReview(reviewId: string, request: FraudReviewUpdateRequest) {
    const response = await fraudHttpClient.patch<FraudReviewCase>(`/api/v1/fraud/reviews/${reviewId}`, request)
    return response.data
  },

  async getAlerts() {
    const response = await fraudHttpClient.get<FraudAlert[]>('/api/v1/fraud/alerts')
    return response.data
  },

  async getModels() {
    const response = await fraudHttpClient.get<FraudModelVersion[]>('/api/v1/fraud/models')
    return response.data
  },

  async transitionModel(modelId: string, targetStatus: FraudModelStatus) {
    const response = await fraudHttpClient.post<FraudModelVersion>(`/api/v1/fraud/models/${modelId}/transition`, { targetStatus })
    return response.data
  },

  async getPolicy() {
    const response = await fraudHttpClient.get<FraudDecisionPolicy>('/api/v1/fraud/policy')
    return response.data
  },

  async setKillSwitch(enabled: boolean) {
    const response = await fraudHttpClient.post<FraudDecisionPolicy>('/api/v1/fraud/policy/kill-switch', { enabled })
    return response.data
  },

  async getDashboard() {
    const response = await fraudHttpClient.get<FraudDashboard>('/api/v1/fraud/dashboard')
    return response.data
  },

  async recalculateDrift() {
    const response = await fraudHttpClient.post('/api/v1/fraud/monitoring/drift/recalculate')
    return response.data
  },
}
