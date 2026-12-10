// AutoMigration Root Jenkinsfile (Automatic DB Pipeline Router)
//
// Selects and executes the matching self-contained pipeline under jenkins/:
//   - jenkins/Jenkinsfile.postgres  (PostgreSQL only)
//   - jenkins/Jenkinsfile.oracle    (Oracle only)
//   - jenkins/Jenkinsfile.all       (Dual-track PostgreSQL + Oracle)
//
// Resolution priority:
//   1. Jenkins environment variable AUTOMIG_DB_PROVIDER:
//        postgres | postgresql | pg   -> jenkins/Jenkinsfile.postgres
//        oracle   | ora               -> jenkins/Jenkinsfile.oracle
//        all      | both              -> jenkins/Jenkinsfile.all
//   2. Branch naming convention (CHANGE_TARGET -> CHANGE_BRANCH -> BRANCH_NAME):
//        postgres, postgres/*, pg/*, *-postgres -> jenkins/Jenkinsfile.postgres
//        oracle, oracle/*, ora/*, *-oracle      -> jenkins/Jenkinsfile.oracle
//   3. Default fallback (e.g. main, master):
//        jenkins/Jenkinsfile.all
//
// Note: Each file in jenkins/ is self-contained and can also be referenced directly
//       via Jenkins Job "Script Path" without using this root router.
//       Target environment is resolved independently from BRANCH_NAME:
//         dev / develop                    -> dev (auto)
//         staging / stage                  -> staging (manual approval)
//         uat                              -> uat (manual approval)
//         prod / production / main / master -> prod (manual approval + BACKUP_CONFIRMED)

def runner = null

node {
    checkout scm
    def targetFile = resolveTargetJenkinsfile()
    echo "[AutoMigration Router] AUTOMIG_DB_PROVIDER='${env.AUTOMIG_DB_PROVIDER ?: ''}' | BRANCH_NAME='${env.BRANCH_NAME ?: ''}' | CHANGE_TARGET='${env.CHANGE_TARGET ?: ''}' | CHANGE_BRANCH='${env.CHANGE_BRANCH ?: ''}' -> '${targetFile}'"

    try {
        env._AUTOMIG_ROUTER_MODE = '1'
        runner = load(targetFile)
    } finally {
        env._AUTOMIG_ROUTER_MODE = null
    }
}

// Execute Declarative Pipeline outside the outer node{} block to avoid nested executor allocation/deadlock
runner.runPipeline()

def resolveTargetJenkinsfile() {
    def configured = env.AUTOMIG_DB_PROVIDER?.trim()?.toLowerCase()
    if (configured) {
        switch (configured) {
            case ['postgres', 'postgresql', 'pg']:
                return 'jenkins/Jenkinsfile.postgres'
            case ['oracle', 'ora']:
                return 'jenkins/Jenkinsfile.oracle'
            case ['all', 'both']:
                return 'jenkins/Jenkinsfile.all'
            default:
                error("Invalid AUTOMIG_DB_PROVIDER='${env.AUTOMIG_DB_PROVIDER}'. Supported values: postgres, oracle, all (or both).")
        }
    }

    def branchCandidates = [env.CHANGE_TARGET, env.CHANGE_BRANCH, env.BRANCH_NAME]
    for (int i = 0; i < branchCandidates.size(); i++) {
        def matched = matchBranchToJenkinsfile(branchCandidates[i])
        if (matched != null) {
            return matched
        }
    }

    return 'jenkins/Jenkinsfile.all'
}

def matchBranchToJenkinsfile(String rawBranch) {
    def b = rawBranch?.trim()?.toLowerCase()
    if (!b) {
        return null
    }

    if (b == 'postgres' || b == 'postgresql' || b == 'pg' ||
        b.startsWith('postgres/') || b.startsWith('pg/') || b.endsWith('-postgres')) {
        return 'jenkins/Jenkinsfile.postgres'
    }

    if (b == 'oracle' || b == 'ora' ||
        b.startsWith('oracle/') || b.startsWith('ora/') || b.endsWith('-oracle')) {
        return 'jenkins/Jenkinsfile.oracle'
    }

    return null
}
