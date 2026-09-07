import logging
from uuid import uuid4

from fastapi import FastAPI
from fastapi import HTTPException
from fastapi.middleware.cors import CORSMiddleware

from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.models import FraudEvaluationRequest, FraudEvaluationResponse, FraudRuleSnapshot
from fraud_shared.rule_engine import default_rules
from fraud_shared.repository import CachedRuleProvider, FraudRepository

logger = logging.getLogger(__name__)

app = FastAPI(title="S2S Fraud Detection API", version="0.1.0")
app.add_middleware(
    CORSMiddleware,
    allow_origins=["http://localhost:5173", "http://127.0.0.1:5173"],
    allow_credentials=False,
    allow_methods=["*"],
    allow_headers=["*"],
)
repository = FraudRepository.from_environment()
rule_provider = CachedRuleProvider(repository) if repository else default_rules
evaluator = FraudEvaluator(rule_provider=rule_provider)


@app.get("/health")
def health() -> dict[str, str]:
    return {"status": "ok"}


@app.post("/api/v1/fraud/evaluate", response_model=FraudEvaluationResponse, response_model_by_alias=True)
def evaluate(request: FraudEvaluationRequest) -> FraudEvaluationResponse:
    result = evaluator.evaluate(request)
    if repository:
        try:
            repository.save_result(uuid4(), request, result)
        except Exception as error:
            logger.exception("Could not persist fraud evaluation")
            raise HTTPException(status_code=503, detail="Fraud result persistence is unavailable") from error
    return result


@app.get("/api/v1/fraud/rules", response_model=list[FraudRuleSnapshot], response_model_by_alias=True)
def get_rules() -> list[FraudRuleSnapshot]:
    return rule_provider()
