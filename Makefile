DOTNET ?= dotnet
DOCKER_BIN ?= docker
NODE ?= node
DOCKER_COMPOSE = $(DOCKER_BIN) compose -f docker-compose.yml
LOCAL_DOCKER_COMPOSE = $(DOCKER_BIN) compose -f docker-compose.yml -f docker-compose.override.yml
SOLUTION = Granary.Api.slnx
API_PROJECT = Granary.Api/Granary.Api.csproj
TEST_PROJECT = Granary.Api.IntegrationTests/Granary.Api.IntegrationTests.csproj
MOBILE_DIR ?= ../Granary.Mobile
APP_CONTAINER ?= granary.api-app
DB_CONTAINER ?= granary.api-postgres
ENV_FILE ?= .env
DOCKER_WAIT_TIMEOUT ?= 60
DOCKER_POLL_INTERVAL ?= 1
POSTGRES_WAIT_TIMEOUT ?= 60
REQUIRED_ENV_VARS = JWT__Secret FRONTEND_BASE_URL Supabase__Url Supabase__Key

ENSURE_DOCKER = if ! command -v "$(DOCKER_BIN)" >/dev/null 2>&1; then \
		echo ""; \
		echo "======================================================================"; \
		echo " ERROR: Docker is not installed!"; \
		echo "----------------------------------------------------------------------"; \
		echo " Docker is a must for Granary.Api (it powers local PostgreSQL 17,"; \
		echo " Testcontainers integration tests, and container services)."; \
		echo " Please install Docker Desktop (macOS / Windows / Linux) or Docker"; \
		echo " Engine (Linux) and try again:"; \
		echo "   https://docs.docker.com/get-docker/"; \
		echo "======================================================================"; \
		echo ""; \
		exit 1; \
	fi; \
	if ! "$(DOCKER_BIN)" info >/dev/null 2>&1; then \
		os_name="$${DOCKER_OS:-$$(uname -s 2>/dev/null || echo Unknown)}"; \
		echo "Docker is not running. Attempting to start Docker service ($$os_name)..."; \
		case "$$os_name" in \
			Darwin*) \
				if command -v open >/dev/null 2>&1 && open -a Docker >/dev/null 2>&1; then \
					true; \
				else \
					echo "Could not start Docker automatically on macOS. Please launch Docker Desktop manually and try again."; \
					exit 1; \
				fi \
				;; \
			Linux*) \
				if command -v systemctl >/dev/null 2>&1 && (systemctl start docker >/dev/null 2>&1 || systemctl --user start docker-desktop >/dev/null 2>&1 || sudo systemctl start docker >/dev/null 2>&1); then \
					true; \
				elif command -v service >/dev/null 2>&1 && (service docker start >/dev/null 2>&1 || sudo service docker start >/dev/null 2>&1); then \
					true; \
				elif command -v powershell.exe >/dev/null 2>&1 && powershell.exe -NoProfile -NonInteractive -Command "Start-Process 'C:\Program Files\Docker\Docker\Docker Desktop.exe'" >/dev/null 2>&1; then \
					true; \
				else \
					echo "Could not start Docker service automatically on Linux. Please run 'sudo systemctl start docker' (or start Docker Desktop) and try again."; \
					exit 1; \
				fi \
				;; \
			MINGW*|MSYS*|CYGWIN*|Windows_NT*) \
				if [ -x "/c/Program Files/Docker/Docker/Docker Desktop.exe" ]; then \
					"/c/Program Files/Docker/Docker/Docker Desktop.exe" >/dev/null 2>&1 & \
				elif command -v powershell.exe >/dev/null 2>&1 && powershell.exe -NoProfile -NonInteractive -Command "if (Test-Path 'C:\Program Files\Docker\Docker\Docker Desktop.exe') { Start-Process 'C:\Program Files\Docker\Docker\Docker Desktop.exe' } else { Start-Service *docker* }" >/dev/null 2>&1; then \
					true; \
				elif command -v cmd.exe >/dev/null 2>&1 && cmd.exe /c "start \"\" \"C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe\"" >/dev/null 2>&1; then \
					true; \
				elif command -v net >/dev/null 2>&1 && (net start com.docker.service >/dev/null 2>&1 || net start docker >/dev/null 2>&1); then \
					true; \
				else \
					echo "Could not start Docker automatically on Windows. Please launch Docker Desktop manually and try again."; \
					exit 1; \
				fi \
				;; \
			*) \
				echo "Unsupported OS ($$os_name) for automatic Docker startup. Please start Docker manually and try again."; \
				exit 1 \
				;; \
		esac; \
		echo "Waiting for Docker engine to be ready..."; \
		elapsed=0; \
		while ! "$(DOCKER_BIN)" info >/dev/null 2>&1; do \
			if [ "$$elapsed" -ge "$(DOCKER_WAIT_TIMEOUT)" ]; then \
				echo "Timed out after $(DOCKER_WAIT_TIMEOUT)s waiting for Docker engine to become ready. Please ensure Docker is running and try again."; \
				exit 1; \
			fi; \
			sleep $(DOCKER_POLL_INTERVAL); \
			elapsed=$$((elapsed + 1)); \
		done; \
		echo "Docker is ready."; \
	fi;

REQUIRE_ENV_FILE = if [ ! -f "$(ENV_FILE)" ]; then \
		echo "$(ENV_FILE) is missing. Copy .env.example to $(ENV_FILE) and fill in your local secrets before running this target."; \
		exit 1; \
	fi;

LOAD_ENV = eval "$$(awk 'BEGIN{FS="="} /^[[:space:]]*(export[[:space:]]+)?[A-Za-z_][A-Za-z0-9_]*[[:space:]]*=/ { raw=$$0; key=$$1; sub(/^[[:space:]]*(export[[:space:]]+)?/, "", key); sub(/[[:space:]]*$$/, "", key); val=substr(raw, index(raw, "=")+1); sub(/\r$$/, "", val); sub(/^[[:space:]]*/, "", val); sub(/[[:space:]]*$$/, "", val); if ((val ~ /^".*"$$/) || (val ~ /^\047.*\047$$/)) { val=substr(val, 2, length(val)-2) } gsub(/\047/, "\047\\\047\047", val); printf "export %s=\047%s\047\n", key, val }' "$(ENV_FILE)")"; \
	if [ -n "$(DB_URL)" ]; then \
		export ConnectionStrings__DefaultConnection_LOCAL="$(DB_URL)"; \
		export IS_IN_CONTAINER=false; \
	fi;

VALIDATE_REQUIRED_ENV = missing_vars=""; \
	$(LOAD_ENV) \
	for var in $(REQUIRED_ENV_VARS); do \
		eval "value=\$$$$var"; \
		if [ -z "$$value" ]; then \
			missing_vars="$$missing_vars $$var"; \
		fi; \
	done; \
	if [ -n "$$missing_vars" ]; then \
		echo "Missing required variables in $(ENV_FILE):$$missing_vars"; \
		echo "Update $(ENV_FILE) and rerun this target."; \
		exit 1; \
	fi;

WAIT_FOR_POSTGRES = echo "Waiting for PostgreSQL container ($(DB_CONTAINER)) to become healthy..."; \
	elapsed=0; \
	until [ "$$("$(DOCKER_BIN)" inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "$(DB_CONTAINER)" 2>/dev/null)" = "healthy" ]; do \
		if [ "$$elapsed" -ge "$(POSTGRES_WAIT_TIMEOUT)" ]; then \
			echo "Timed out after $(POSTGRES_WAIT_TIMEOUT)s waiting for $(DB_CONTAINER) to become healthy."; \
			exit 1; \
		fi; \
		sleep 1; \
		elapsed=$$((elapsed + 1)); \
	done; \
	echo "PostgreSQL is healthy.";

ENSURE_DB = $(LOAD_ENV) \
	conn="$${ConnectionStrings__DefaultConnection_LOCAL:-$${ConnectionStrings__DefaultConnection:-}}"; \
	lower_conn="$$(printf '%s' "$$conn" | tr '[:upper:]' '[:lower:]')"; \
	case "$$lower_conn" in \
		""|*host=localhost*|*host=127.0.0.1*|*host=::1*|*://localhost*|*://127.0.0.1*|*@localhost*|*@127.0.0.1*) \
			$(ENSURE_DOCKER) \
			$(DOCKER_COMPOSE) --env-file "$(ENV_FILE)" up -d db; \
			$(WAIT_FOR_POSTGRES) \
			;; \
		*) \
			echo "Remote PostgreSQL target detected — skipping local Docker database startup." \
			;; \
	esac;

.PHONY: check-env
check-env: ## Validate required local .env variables before running managed targets
	@$(REQUIRE_ENV_FILE)
	@$(VALIDATE_REQUIRED_ENV)

.PHONY: init-certs
init-certs: ## Ensure the local ASP.NET Core HTTPS development certificate is generated and trusted
	@$(DOTNET) dev-certs https --check --trust >/dev/null 2>&1 || $(DOTNET) dev-certs https --trust || $(DOTNET) dev-certs https

.PHONY: start-docker
start-docker: ## Ensure Docker is installed and start the Docker service if stopped
	@$(ENSURE_DOCKER)

.PHONY: ensure-db
ensure-db: check-env ## Auto-detect DB target: start Docker Postgres for localhost, skip for remote DB (pass DB_URL=... to override)
	@$(ENSURE_DB)

.PHONY: db-up
db-up: check-env start-docker ## Force-start the local PostgreSQL 17 container and wait until healthy
	@$(DOCKER_COMPOSE) --env-file "$(ENV_FILE)" up -d db
	@$(WAIT_FOR_POSTGRES)

.PHONY: db-down
db-down: start-docker ## Stop the local PostgreSQL 17 container
	@$(DOCKER_COMPOSE) --env-file "$(ENV_FILE)" stop db

.PHONY: db-shell
db-shell: check-env start-docker ## Open an interactive psql shell inside the PostgreSQL container
	@$(LOAD_ENV) "$(DOCKER_BIN)" exec -it "$(DB_CONTAINER)" psql -U "$$POSTGRES_USER" -d "$$POSTGRES_DB"

# --- Development ---
.PHONY: dev
dev: check-env init-certs ensure-db ## Start the ASP.NET Core API on https://localhost:7290 (auto-detects local vs remote DB)
	@echo "Starting Granary.Api development runtime..."
	@echo "Swagger UI: https://localhost:7290/swagger"
	@$(LOAD_ENV) $(DOTNET) run --project "$(API_PROJECT)" --launch-profile https

.PHONY: watch
watch: check-env init-certs ensure-db ## Start the ASP.NET Core API with hot reload (auto-detects local vs remote DB)
	@echo "Starting Granary.Api with hot reload..."
	@echo "Swagger UI: https://localhost:7290/swagger"
	@$(LOAD_ENV) $(DOTNET) watch --project "$(API_PROJECT)" run --launch-profile https

.PHONY: dev-app
dev-app: check-env init-certs ensure-db ## Start both Granary.Api and Granary.Mobile (user-app) concurrently
	@echo "Starting Granary.Api (https://localhost:7290/swagger) and Granary.Mobile user-app (http://localhost:4200)..."
	@trap 'kill 0' INT TERM EXIT; \
	($(LOAD_ENV) $(DOTNET) run --project "$(API_PROJECT)" --launch-profile https) & \
	(cd "$(MOBILE_DIR)" && $(NODE) --run start:user) & \
	wait

.PHONY: dev-all
dev-all: check-env init-certs ensure-db ## Start Granary.Api + Granary.Mobile user-app (:4200) + admin-app (:4201)
	@echo "Starting Granary.Api (:7290), user-app (:4200), and admin-app (:4201)..."
	@trap 'kill 0' INT TERM EXIT; \
	($(LOAD_ENV) $(DOTNET) run --project "$(API_PROJECT)" --launch-profile https) & \
	(cd "$(MOBILE_DIR)" && $(NODE) --run start:user) & \
	(cd "$(MOBILE_DIR)" && $(NODE) --run start:admin) & \
	wait

.PHONY: dev-compose
dev-compose: check-env start-docker ## Start the full local Docker Compose stack (db + granary.api)
	$(LOCAL_DOCKER_COMPOSE) --env-file "$(ENV_FILE)" up -d --build

# --- Build, Test & Database Migrations ---
.PHONY: restore
restore: ## Restore NuGet packages across the solution
	$(DOTNET) restore "$(SOLUTION)"

.PHONY: build
build: ## Build the solution cleanly with zero-warning verification (--no-incremental)
	$(DOTNET) build "$(SOLUTION)" --no-incremental

.PHONY: format
format: ## Format C# code across the solution using dotnet format
	$(DOTNET) format "$(SOLUTION)"

.PHONY: format-check
format-check: ## Verify C# formatting and code style without modifying files
	$(DOTNET) format "$(SOLUTION)" --verify-no-changes

.PHONY: test
test: start-docker ## Run the PostgreSQL Testcontainers integration test suite (pass FILTER=... to narrow)
	@if [ -n "$(FILTER)" ]; then \
		$(DOTNET) test "$(SOLUTION)" --filter "$(FILTER)"; \
	else \
		$(DOTNET) test "$(SOLUTION)"; \
	fi

.PHONY: test-cov
test-cov: start-docker ## Run the integration test suite with XPlat Code Coverage collection
	$(DOTNET) test "$(SOLUTION)" --collect:"XPlat Code Coverage"

.PHONY: verify
verify: start-docker ## Run the full backend verification gate (clean build + all integration tests)
	$(DOTNET) build "$(SOLUTION)" --no-incremental
	$(DOTNET) test "$(SOLUTION)" --no-build

.PHONY: migrate
migrate: check-env ensure-db ## Apply EF Core database migrations (auto-detects local vs remote DB)
	@$(LOAD_ENV) $(DOTNET) ef database update --project "$(API_PROJECT)" --startup-project "$(API_PROJECT)"

.PHONY: migration-add
migration-add: ## Add a new EF Core migration (usage: make migration-add NAME=MyMigration)
	@if [ -z "$(NAME)" ]; then \
		echo "Usage: make migration-add NAME=<MigrationName>"; \
		exit 1; \
	fi
	$(DOTNET) ef migrations add "$(NAME)" --project "$(API_PROJECT)" --startup-project "$(API_PROJECT)"

.PHONY: clean
clean: ## Clean build artifacts across the solution
	$(DOTNET) clean "$(SOLUTION)"

# --- Container / VPS Stack ---
.PHONY: up
up: check-env start-docker ## Build and start the production Docker Compose stack
	@echo "Starting Granary.Api Docker stack..."
	$(DOCKER_COMPOSE) --env-file "$(ENV_FILE)" up -d --build

.PHONY: down
down: start-docker ## Stop and remove the Docker Compose stack
	@echo "Stopping Granary.Api Docker stack..."
	$(DOCKER_COMPOSE) down

.PHONY: logs
logs: start-docker ## Tail logs from the granary.api container
	$(DOCKER_COMPOSE) logs -f granary.api

.PHONY: shell
shell: start-docker ## Open a shell inside the running granary.api container
	"$(DOCKER_BIN)" exec -it "$(APP_CONTAINER)" sh

# --- Help ---
.PHONY: help
help: ## Show available Granary.Api Makefile commands
	@echo "Granary.Api Makefile Commands:"
	@awk 'BEGIN {FS = ":.*?## "} /^[a-zA-Z0-9_-]+:.*?## / {printf "  \033[36m%-18s\033[0m %s\n", $$1, $$2}' $(MAKEFILE_LIST)

.DEFAULT_GOAL := help
