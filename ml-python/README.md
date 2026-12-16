# PulseGuard ML Service (placeholder)

Python FastAPI service will be built here in **Task 7 (Abdullah)** and **Task 8 (Aimen)**:

- Anomaly detection on latency logs (Pandas, NumPy, scikit-learn `IsolationForest`, z-score baseline).
- Weekly uptime and response-time reports (Matplotlib → PDF/PNG).

The service is internal-only and will require an internal API key (`ML_INTERNAL_API_KEY`, see
`.env.example`). Monitoring in the C# backend must keep working if this service is offline.
