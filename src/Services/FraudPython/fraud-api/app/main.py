from fastapi import FastAPI
from fastapi.middleware.cors import CORSMiddleware

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.models import FraudEvaluationRequest, FraudEvaluationResponse, FraudRuleSnapshot
from fraud_shared.rule_engine import default_rules

app = FastAPI(title="S2S Fraud Detection API", version="0.1.0")
app.add_middleware(
    CORSMiddleware,
    allow_origins=["http://localhost:5173", "http://127.0.0.1:5173"],
    allow_credentials=False,
    allow_methods=["*"],
    allow_headers=["*"],
)
evaluator = FraudEvaluator()


@app.get("/health")
def health() -> dict[str, str]:
    return {"status": "ok"}


@app.post("/api/v1/fraud/evaluate", response_model=FraudEvaluationResponse, response_model_by_alias=True)
def evaluate(request: FraudEvaluationRequest) -> FraudEvaluationResponse:
    return evaluator.evaluate(request)


@app.get("/api/v1/fraud/rules", response_model=list[FraudRuleSnapshot], response_model_by_alias=True)
def get_rules() -> list[FraudRuleSnapshot]:
    return default_rules()
