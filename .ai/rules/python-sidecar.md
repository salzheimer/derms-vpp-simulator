# Python AI Sidecar Rules (`src/Rva.Intelligence`)

The sidecar will forecast load and recommend dispatch for the C# core to weigh. Today it is a placeholder: a FastAPI service whose forecast is a fixed series. This rule says what holds now, what any change must follow, and where `main.py` does not follow it yet. Fixing those gaps changes `src/`, so they are listed in `.ai/plans/AI_HARNESS_PLAN.md`, section 7, item 7.

## 1. The Consultant constraint

This is the single most important rule for this module: **the sidecar has no dispatch authority.** It returns recommendations; the C# core decides, caps every command by the grid's limits, and treats the sidecar's output as untrusted input (`.ai/rules/security.md`, "AI output is untrusted input"). In code, that means the sidecar:

* **never writes to the grid or the backend:** no `POST`, `PUT`, `PATCH`, or `DELETE` to the backend (`BACKEND_URL`), whose write endpoints include `POST /api/topology/grid-state-events`; reads only, and only through a published endpoint or contract;
* **never publishes to MQTT**, so it can never reach a device; it may subscribe to telemetry;
* **never writes to `rva_core` or `rva_telemetry`**, and connects to neither as a user that can write;
* **never sends a command**: a recommendation describes what the sidecar expects and suggests, never an instruction the core must follow (section 3).

Today `main.py` meets these by doing nothing: it creates an `httpx` client for `BACKEND_URL` and never uses it, and it connects to neither MQTT nor Redis. A test checks the constraint once test tooling exists (section 8).

## 2. What exists today

`main.py`, one file, holds everything: settings, request and response models, the FastAPI app, and its routes. Port 8000.

| Route | Returns |
|---|---|
| `GET /health` | `status` (`healthy`, or `loading` before models load), `timestamp`, `version`, `uptime_seconds`; the CI image check calls it |
| `GET /ready` | 200 `{"ready": true}`, or 503 while models load |
| `GET /live` | 200 `{"alive": true}` |
| `GET /status` | service name, version, uptime, `models_loaded`, `environment`, time |
| `POST /forecast` | a `ForecastResponse` (section 3); today a fixed 60-value series and a fixed text recommendation |

**Settings** are a `pydantic-settings` class read from the environment (and a `.env` file): `ENVIRONMENT`, `LOG_LEVEL`, `BACKEND_URL`, `MQTT_HOST`, `MQTT_PORT`, `REDIS_URL`. A new setting is a field on `Settings` with an environment alias, never a value read ad hoc from `os.environ`. Secrets follow `security.md`, "Secrets".

**Placeholders:** startup marks models as loaded without loading one; the LSTM, the Redis connection, and the MQTT subscription are `TODO`s. Nothing calls the sidecar yet: the C# core's calls, their Polly circuit breaker, and its Safe-Fail defaults arrive in Phase 2 (`.ai/plans/MASTER_PLAN.md`). Until then, assume the sidecar can be slow, down, or tripped, and do not build fallback logic for the core's side of the call into the sidecar.

## 3. The shape of a recommendation

Any change to `POST /forecast`, or any new route that returns a forecast or a recommendation, returns:

* **an advisory flag**, always true, so no reader can take it for a command;
* **a confidence** for this forecast, a number from 0 to 1 that the model computed, not a constant;
* **a valid-until time**, with a UTC offset, after which the core ignores it;
* **the model version** that produced it, so a recommendation can be traced to its model;
* any suggestion as structured values (for example kW by interval) for the core to check against the grid's limits, not free text.

Where `main.py` does not follow this yet (section 7, item 7): `ForecastResponse` has no advisory flag, valid-until time, or model version; `confidence_interval` is a fixed 0.95 level, not a per-forecast confidence; `is_confident` is always true; and `recommendation` is free text that reads as an instruction ("Dispatch 40% of fleet…").

## 4. Input validation

* Every request is a Pydantic model whose every field has its type, bounds, and unit stated: ranges with `ge`/`le`, list lengths, and times with a UTC offset. A request that fails validation is rejected (FastAPI answers 422) before any model or data source is called.
* Identify grid nodes by their natural codes, as external callers of the backend do (`.ai/rules/module-conventions.md`, section 9).

Where `main.py` does not follow this yet: `historical_soc` has no length, range, or unit; `substation_id` is a free string; `timestamp` defaults to `datetime.utcnow()`, a time with no offset.

## 5. Errors and time

* **No response carries internal details**: no exception text, stack trace, file path, or connection string (`security.md`, "No internal details in responses"). Log the exception; return a fixed message. The backend's problem+json format does not apply here yet: the sidecar returns FastAPI's `{"detail": ...}`.
* An `HTTPException` the code raises on purpose (a 503 while models load) must not be caught and turned into a 500.
* Times are timezone-aware UTC (`datetime.now(timezone.utc)`), never `datetime.utcnow()`.

Where `main.py` does not follow this yet: `POST /forecast` returns `detail=str(e)` on any exception; its `except Exception` also catches its own 503 `HTTPException` and returns it as a 500 (latent today, because models always count as loaded); and every time it creates comes from `datetime.utcnow()`.

Logging uses the standard `logging` module, with the level from `LOG_LEVEL`. The output is plain text today; `python-json-logger` is installed but unused, despite the module docstring's mention of JSON.

## 6. Data sources

Use only what `requirements.txt` provides, and add a dependency only in a step whose plan names it.

| Source | Package | Today |
|---|---|---|
| The backend's HTTP API | `httpx` | A client is created at startup and never used |
| Redis (cache, real-time state) | `redis` (`redis.asyncio`) | Installed, not connected (`REDIS_URL`) |
| MQTT telemetry | `paho-mqtt` | Installed, not connected (`MQTT_HOST`, `MQTT_PORT`) |
| Time series in TimescaleDB | None | No driver is installed; the step that first reads it adds one |

MQTT topics follow the deployment's topic root (`Rva:Deployment:MqttTopicRoot`, for example `rva/dev`). `main.py`'s default subscription, `vpp/telemetry/+`, does not yet (section 7, item 7).

Model and data libraries: `torch` (installed from the CPU-only index in the image), `numpy`, `pandas`, `scikit-learn`, `tslearn`. Python 3.12 (`python:3.12-slim`).

## 7. Project layout and the image

* `src/Rva.Intelligence/` holds `main.py`, `requirements.txt` (runtime), `requirements-dev.txt` (test and lint tools, never in the image), the `Dockerfile`, and `.dockerignore`.
* **The image contains only what `.dockerignore` lets in and the `Dockerfile` copies**: today `main.py` and `requirements.txt`. A new source file or package needs both changed in the same pull request, or the image ships without it while local runs still work.
* The image runs as a non-root user (`rva`, uid 10001); keep it that way.
* Compose runs the sidecar under the `intelligence` profile (`infrastructure/docker/docker-compose.yml`).

## 8. Tests and lint

The commands are in `.agents/skills/verify/SKILL.md` ("Python"), and the test rules in `.ai/rules/testing.md`, section 3 (pytest and `pytest-asyncio`, both in `requirements-dev.txt`, with `ruff`). No tests or lint configuration exist yet; the only sidecar check today is CI's image build and its `GET /health` call. Setting up the tooling is its own step (`AI_HARNESS_PLAN.md`, section 7, item 4), and its first tests check the Consultant constraint: the app has only the routes in section 2 (besides FastAPI's own `/docs` and `/openapi.json`), a forecast carries the advisory flag and a valid-until time in the future, and no code calls a writing method on the backend client or publishes to MQTT.
