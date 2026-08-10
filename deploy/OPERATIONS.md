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
| Grafana | `http://localhost:3000` |

`postgres-core-init` chay cac script `001` den `007`; `postgres-fraud-init` chay script `008`.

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
