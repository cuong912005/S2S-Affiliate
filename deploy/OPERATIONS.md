# Docker, CI/CD va van hanh

## Docker Compose local

Khoi dong dependency va service:

```powershell
docker compose -f deploy\docker\docker-compose.yml up -d
```

Port local:

| Service | URL |
|---|---|
| Tracking API | `http://localhost:8081` |
| Postback API | `http://localhost:8082` |
| Management API | `http://localhost:8083` |
| Dashboard API | `http://localhost:8084` |
| Fraud API | `http://localhost:8088` |
| MinIO | `http://localhost:9001` |
| Kibana | `http://localhost:5601` |
| Logstash HTTP input | `http://localhost:5000` |
| Grafana | `http://localhost:3000` |

`postgres-core-init` chay cac migration Core `001` den `007`, `011` den `016`, sau do seed `009`; `postgres-fraud-init` chay script `008` va seed `010`.

## Logging va ELK local

Docker Compose tu dong cau hinh pipeline `NLog -> Logstash -> Elasticsearch` va import dashboard Kibana. Cac log co cac truong `service.name`, `service.environment`, `level`, `logger`, `traceId`, `message`; queue-monitor co them `logType`, `action`, `success`, `duration`.

Khoi dong rieng ELK:

```powershell
docker compose -f deploy\docker\docker-compose.yml up -d elasticsearch elasticsearch-init logstash kibana kibana-init
```

Kiem tra pipeline va gui mot log smoke-test:

```powershell
Invoke-RestMethod http://localhost:9200/_cluster/health
Invoke-RestMethod -Method Post -ContentType application/json -Uri http://localhost:5000 -Body '{"@timestamp":"2026-01-01T00:00:00Z","service":{"name":"local-smoke-test","environment":"Development"},"level":"Info","logger":"smoke-test","message":"ELK pipeline is ready"}'
Invoke-RestMethod 'http://localhost:9200/s2s-logs-*/_search?q=service.name:local-smoke-test'
```

Mo `http://localhost:5601/app/dashboards#/view/s2s-local-logging`. Dashboard **S2S Local Logging** tu lam moi moi 10 giay va mac dinh hien thi 24 gio gan nhat. Neu thay doi saved objects, chay lai `kibana-init` bang `docker compose ... run --rm kibana-init`.

## Jenkins CI

Pipeline o `deploy/jenkins/Jenkinsfile` gom:

1. Restore.
2. Build Release.
3. Test .NET va compile Python.
4. Build image tung artifact.
5. Push image len registry.

Can tao credential Jenkins:

- `container-registry-url`
- `container-registry-credentials`

## Kubernetes va Helm

Manifest thuan nam o `deploy/k8s`.
Helm chart nam o `deploy/helm/s2s-affiliate`.

Deploy Helm:

```powershell
helm upgrade --install s2s-affiliate deploy\helm\s2s-affiliate -n s2s-affiliate --create-namespace
```

## Argo CD

Application mau nam o `deploy/argocd/s2s-affiliate-app.yaml`.

Can sua:

- `repoURL`
- image registry/tag trong `values.yaml`
- secret production

## Ghi chu van hanh

- Secret khong commit gia tri production.
- Migration nen chay bang job rieng trong pipeline hoac init job Kubernetes.
- Kafka topic co the tao bang `kafka-init` local hoac init container tren cluster.
- Log ghi stdout de Docker/Kubernetes thu gom vao Elasticsearch.
