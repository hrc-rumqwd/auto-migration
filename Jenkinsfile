// AutoMigration Declarative Pipeline (Trunk-Based + Docker-in-Docker)
// PRs: SQLFluff Lint + Static Validate + Parallel Ephemeral Dry-Run & Idempotency
// Main/Master: Build & Push Immutable Image -> Promote dev -> staging -> uat (approval) -> prod (approval + backup check)

pipeline {
    agent any

    options {
        timestamps()
        disableConcurrentBuilds()
        buildDiscarder(logRotator(numToKeepStr: '30'))
    }

    environment {
        DOCKER_REGISTRY   = "${env.AUTOMIG_REGISTRY ?: 'registry.internal/platform'}"
        IMAGE_NAME        = 'auto-migration'
        GIT_SHORT_SHA     = "${env.GIT_COMMIT ? env.GIT_COMMIT.take(12) : env.BUILD_NUMBER}"
        IMMUTABLE_IMAGE   = "${DOCKER_REGISTRY}/${IMAGE_NAME}:${GIT_SHORT_SHA}"
        POSTGRES_IMAGE    = 'postgres:17-alpine'
        ORACLE_IMAGE      = 'gvenzl/oracle-free:23-slim-faststart'
        SQLFLUFF_IMAGE    = 'sqlfluff/sqlfluff:3.3.1'
    }

    stages {
        stage('SQL Lint & Static Validate') {
            steps {
                script {
                    echo '=== [1/3] SQLFluff Lint (PostgreSQL) ==='
                    runSqlFluff('lint/.sqlfluff-postgres', 'migrations/postgres')

                    echo '=== [2/3] SQLFluff Lint (Oracle) ==='
                    runSqlFluff('lint/.sqlfluff-oracle', 'migrations/oracle', '--ignore parsing')

                    sh '''
                        set -euo pipefail
                        echo "=== [3/3] Build Candidate Image & Run Destructive SQL Guard ==="
                        docker build -t "${IMMUTABLE_IMAGE}" .
                        docker run --rm "${IMMUTABLE_IMAGE}" validate --scripts-path /app/migrations/postgres
                        docker run --rm "${IMMUTABLE_IMAGE}" validate --scripts-path /app/migrations/oracle
                    '''
                }
            }
        }

        stage('Ephemeral DB Dry-Run & Idempotency') {
            when {
                changeRequest()
            }
            parallel {
                stage('Postgres Dry-Run') {
                    steps {
                        runEphemeralDryRun('postgres', "${env.IMMUTABLE_IMAGE}")
                    }
                }
                stage('Oracle Dry-Run') {
                    steps {
                        runEphemeralDryRun('oracle', "${env.IMMUTABLE_IMAGE}")
                    }
                }
            }
        }

        stage('Push Immutable Image') {
            when {
                allOf {
                    anyOf {
                        branch 'main'
                        branch 'master'
                    }
                    expression { return env.AUTOMIG_REGISTRY?.trim() }
                }
            }
            steps {
                script {
                    if (env.DOCKER_REGISTRY.startsWith('localhost:') || env.DOCKER_REGISTRY.startsWith('127.0.0.1:')) {
                        sh 'docker push "${IMMUTABLE_IMAGE}"'
                    } else {
                        withCredentials([usernamePassword(
                            credentialsId: 'docker-registry-creds',
                            usernameVariable: 'REGISTRY_USER',
                            passwordVariable: 'REGISTRY_PASS'
                        )]) {
                            sh '''
                                set -euo pipefail
                                echo "${REGISTRY_PASS}" | docker login "${DOCKER_REGISTRY}" -u "${REGISTRY_USER}" --password-stdin
                                docker push "${IMMUTABLE_IMAGE}"
                            '''
                        }
                    }
                }
            }
        }

        stage('Deploy Dev') {
            when {
                anyOf {
                    branch 'main'
                    branch 'master'
                }
            }
            steps {
                deployEnvironment('dev', 'db-conn-postgres-dev', 'db-conn-oracle-dev', "${env.IMMUTABLE_IMAGE}")
            }
        }

        stage('Deploy Staging') {
            when {
                anyOf {
                    branch 'main'
                    branch 'master'
                }
            }
            steps {
                deployEnvironment('staging', 'db-conn-postgres-staging', 'db-conn-oracle-staging', "${env.IMMUTABLE_IMAGE}")
            }
        }

        stage('Deploy UAT') {
            when {
                anyOf {
                    branch 'main'
                    branch 'master'
                }
            }
            steps {
                script {
                    if (!hasCredential('db-conn-postgres-uat') && !hasCredential('db-conn-oracle-uat')) {
                        echo '[SKIP] Neither db-conn-postgres-uat nor db-conn-oracle-uat is configured — skipping UAT.'
                        return
                    }
                    input message: 'Approve database migration deployment to UAT?', ok: 'Deploy UAT'
                    deployEnvironment('uat', 'db-conn-postgres-uat', 'db-conn-oracle-uat', "${env.IMMUTABLE_IMAGE}")
                }
            }
        }

        stage('Deploy Prod') {
            when {
                anyOf {
                    branch 'main'
                    branch 'master'
                }
            }
            steps {
                script {
                    if (!hasCredential('db-conn-postgres-prod') && !hasCredential('db-conn-oracle-prod')) {
                        echo '[SKIP] Neither db-conn-postgres-prod nor db-conn-oracle-prod is configured — skipping Prod.'
                        return
                    }
                    def approval = input(
                        message: 'Approve database migration deployment to PRODUCTION?',
                        ok: 'Deploy Prod',
                        parameters: [
                            booleanParam(
                                name: 'BACKUP_CONFIRMED',
                                defaultValue: false,
                                description: 'Confirm that pre-deployment database backup has been completed and verified'
                            )
                        ]
                    )
                    if (!approval) {
                        error('Production deployment aborted: BACKUP_CONFIRMED checkbox must be checked.')
                    }
                    deployEnvironment('prod', 'db-conn-postgres-prod', 'db-conn-oracle-prod', "${env.IMMUTABLE_IMAGE}")
                }
            }
        }
    }

    post {
        always {
            sh 'docker image prune -f --filter "until=24h" || true'
        }
    }
}

def runEphemeralDryRun(String provider, String imageRef) {
    def suffix = "${provider}-${env.BUILD_NUMBER}"
    def netName = "automig-pr-${suffix}"
    def dbHost = "automig-ephem-${suffix}"

    try {
        if (provider == 'postgres') {
            sh """
                set -euo pipefail
                docker network create "${netName}"
                docker run -d --name "${dbHost}" --network "${netName}" \
                    -e POSTGRES_USER=appuser -e POSTGRES_PASSWORD=apppass -e POSTGRES_DB=ephemeraldb \
                    "${env.POSTGRES_IMAGE}"

                for i in \$(seq 1 30); do
                    if docker exec "${dbHost}" pg_isready -U appuser -d ephemeraldb >/dev/null 2>&1; then
                        break
                    fi
                    sleep 2
                done

                CONN="Host=${dbHost};Port=5432;Database=ephemeraldb;Username=appuser;Password=apppass"
                docker run --rm --network "${netName}" -e AUTOMIGRATION_CONNECTION_STRING="\${CONN}" "${imageRef}" \
                    migrate --provider postgres --scripts-path /app/migrations/postgres --applied-by "jenkins-pr-${env.BUILD_NUMBER}"

                echo "=== Verifying Idempotency (2nd run must execute 0 scripts) ==="
                OUT=\$(docker run --rm --network "${netName}" -e AUTOMIGRATION_CONNECTION_STRING="\${CONN}" "${imageRef}" \
                    migrate --provider postgres --scripts-path /app/migrations/postgres --applied-by "jenkins-pr-${env.BUILD_NUMBER}")
                echo "\${OUT}"
                echo "\${OUT}" | grep -q "Executed 0 script(s)"
            """
        } else {
            sh """
                set -euo pipefail
                docker network create "${netName}"
                docker run -d --name "${dbHost}" --network "${netName}" \
                    -e ORACLE_PASSWORD=apppass -e APP_USER=appuser -e APP_USER_PASSWORD=apppass \
                    "${env.ORACLE_IMAGE}"

                for i in \$(seq 1 45); do
                    if docker exec "${dbHost}" healthcheck.sh >/dev/null 2>&1; then
                        break
                    fi
                    sleep 3
                done

                CONN="Data Source=${dbHost}:1521/FREEPDB1;User Id=appuser;Password=apppass;"
                docker run --rm --network "${netName}" -e AUTOMIGRATION_CONNECTION_STRING="\${CONN}" "${imageRef}" \
                    migrate --provider oracle --scripts-path /app/migrations/oracle --applied-by "jenkins-pr-${env.BUILD_NUMBER}"

                echo "=== Verifying Idempotency (2nd run must execute 0 scripts) ==="
                OUT=\$(docker run --rm --network "${netName}" -e AUTOMIGRATION_CONNECTION_STRING="\${CONN}" "${imageRef}" \
                    migrate --provider oracle --scripts-path /app/migrations/oracle --applied-by "jenkins-pr-${env.BUILD_NUMBER}")
                echo "\${OUT}"
                echo "\${OUT}" | grep -q "Executed 0 script(s)"
            """
        }
    } finally {
        sh """
            docker rm -f "${dbHost}" >/dev/null 2>&1 || true
            docker network rm "${netName}" >/dev/null 2>&1 || true
        """
    }
}

def hasCredential(String credId) {
    try {
        withCredentials([string(credentialsId: credId, variable: '_PROBE')]) {
            return true
        }
    } catch (Exception e) {
        if (e.getClass().getSimpleName().contains('CredentialNotFound') || e.message?.contains('Could not find credentials entry')) {
            return false
        }
        throw e
    }
}

def tryDeployProvider(String envName, String provider, String credId, String imageRef) {
    if (!hasCredential(credId)) {
        echo "[SKIP] Credential '${credId}' not configured — skipping ${envName}/${provider}."
        return
    }
    withCredentials([string(credentialsId: credId, variable: 'TARGET_CONN')]) {
        deployProvider(envName, provider, "${TARGET_CONN}", imageRef)
    }
}

def deployEnvironment(String envName, String pgCredId, String oraCredId, String imageRef) {
    parallel(
        "${envName}-postgres": {
            tryDeployProvider(envName, 'postgres', pgCredId, imageRef)
        },
        "${envName}-oracle": {
            tryDeployProvider(envName, 'oracle', oraCredId, imageRef)
        }
    )
}

def deployProvider(String envName, String provider, String targetConn, String imageRef) {
    def suffix = "${envName}-${provider}-${env.BUILD_NUMBER}"
    def netName = "automig-ephem-net-${suffix}"
    def dbHost = "automig-ephem-${suffix}"
    def reportDir = "${env.WORKSPACE}/reports"
    def reportFile = "drift-report-${envName}-${provider}.md"

    sh "mkdir -p '${reportDir}'"

    try {
        def ephemConn = ''
        if (provider == 'postgres') {
            sh """
                set -euo pipefail
                docker network create "${netName}"
                docker run -d --name "${dbHost}" --network "${netName}" \
                    -e POSTGRES_USER=appuser -e POSTGRES_PASSWORD=apppass -e POSTGRES_DB=ephemeraldb \
                    "${env.POSTGRES_IMAGE}"
                for i in \$(seq 1 30); do
                    if docker exec "${dbHost}" pg_isready -U appuser -d ephemeraldb >/dev/null 2>&1; then break; fi
                    sleep 2
                done
            """
            ephemConn = "Host=${dbHost};Port=5432;Database=ephemeraldb;Username=appuser;Password=apppass"
        } else {
            sh """
                set -euo pipefail
                docker network create "${netName}"
                docker run -d --name "${dbHost}" --network "${netName}" \
                    -e ORACLE_PASSWORD=apppass -e APP_USER=appuser -e APP_USER_PASSWORD=apppass \
                    "${env.ORACLE_IMAGE}"
                for i in \$(seq 1 45); do
                    if docker exec "${dbHost}" healthcheck.sh >/dev/null 2>&1; then break; fi
                    sleep 3
                done
            """
            ephemConn = "Data Source=${dbHost}:1521/FREEPDB1;User Id=appuser;Password=apppass;"
        }

        withEnv([
            "TARGET_CONN=${targetConn}",
            "EPHEM_CONN=${ephemConn}"
        ]) {
            sh """
                set -euo pipefail
                echo "=== [${envName}][${provider}] Running Drift Check ==="
                DRIFT_CID=\$(docker create --network "${netName}" \
                    -e AUTOMIGRATION_CONNECTION_STRING="\${TARGET_CONN}" \
                    -e AUTOMIGRATION_EPHEMERAL_CONNECTION_STRING="\${EPHEM_CONN}" \
                    "${imageRef}" drift-check \
                        --provider "${provider}" \
                        --scripts-path "/app/migrations/${provider}" \
                        --report-path "/tmp/${reportFile}")
                DRIFT_EXIT=0
                docker start -a "\${DRIFT_CID}" || DRIFT_EXIT=\$?
                docker cp "\${DRIFT_CID}:/tmp/${reportFile}" "${reportDir}/${reportFile}" >/dev/null 2>&1 || true
                docker rm -f "\${DRIFT_CID}" >/dev/null 2>&1 || true
                if [ "\${DRIFT_EXIT}" -ne 0 ]; then
                    exit "\${DRIFT_EXIT}"
                fi

                echo "=== [${envName}][${provider}] Executing Migration ==="
                docker run --rm \
                    -e AUTOMIGRATION_CONNECTION_STRING="\${TARGET_CONN}" \
                    "${imageRef}" migrate \
                        --provider "${provider}" \
                        --scripts-path "/app/migrations/${provider}" \
                        --applied-by "jenkins-${envName}-${env.BUILD_NUMBER}"
            """
        }
    } finally {
        archiveArtifacts artifacts: "reports/${reportFile}", allowEmptyArchive: true
        sh """
            docker rm -f "${dbHost}" >/dev/null 2>&1 || true
            docker network rm "${netName}" >/dev/null 2>&1 || true
        """
    }
}

def runSqlFluff(String configRelPath, String targetRelPath, String extraFlags = '') {
    // Use docker create + docker cp (only lint/ & migrations/) instead of -v "${WORKSPACE}:/work"
    // so Jenkins with docker.sock works without host-path mapping or copying .git/bin/obj.
    sh """
        set -euo pipefail
        CID=\$(docker create -w /work "${env.SQLFLUFF_IMAGE}" \
            lint ${extraFlags} --config "/work/${configRelPath}" "/work/${targetRelPath}")
        trap 'docker rm -f "\${CID}" >/dev/null 2>&1 || true' EXIT
        docker cp "${env.WORKSPACE}/lint" "\${CID}:/work/lint"
        docker cp "${env.WORKSPACE}/migrations" "\${CID}:/work/migrations"
        docker start -a "\${CID}"
    """
}
