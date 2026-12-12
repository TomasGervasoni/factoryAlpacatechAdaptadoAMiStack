# policies/review_severity.rego
#
# QUÉ HACE
#   Clasifica un hallazgo de review en Blocker / Concern / Nit a partir de su
#   categoría y de señales objetivas. La severidad que propone el agente es
#   ignorada a propósito: la policy es la autoridad y solo puede escalar.
#
# INPUT (JSON)
#   {
#     "finding": {
#       "id": "F-014",
#       "file": "src/Factory.Api/Auth.cs",
#       "line": 42,
#       "category": "security",
#       "signals": ["auth_bypass"],
#       "severity": "Concern"
#     }
#   }
#
#   Categorías: architecture, correctness, security, performance, reuse, tests.
#   Señales de escalado: security_critical, data_loss, auth_bypass, afip_invalid,
#   secret_leak, tenant_isolation_break, perf_regression, test_gap, race_condition,
#   contract_drift.
#
# USO
#   opa eval -d policies/review_severity.rego -i finding.json "data.factory.review.severity_for(input.finding)"
#   opa eval -d policies/review_severity.rego -i findings.json "data.factory.review.counts"
#   opa test policies/review_severity.rego -v
#
# NOTA: en Sprint 0 la CLI aplica la misma tabla en C#; esta policy documenta y
# valida la regla para CI. Mantené ambas en sincronía.

package factory.review

import rego.v1

blocker_signals := {
	"security_critical",
	"data_loss",
	"auth_bypass",
	"afip_invalid",
	"secret_leak",
	"tenant_isolation_break",
}

concern_signals := {
	"perf_regression",
	"test_gap",
	"race_condition",
	"contract_drift",
}

category_default := {
	"architecture": "Concern",
	"correctness": "Concern",
	"security": "Concern",
	"performance": "Nit",
	"reuse": "Nit",
	"tests": "Nit",
}

findings := object.get(input, "findings", [])

category_of(finding) := lower(object.get(finding, "category", ""))

signals_of(finding) := object.get(finding, "signals", [])

has_signal(finding, signal_set) if {
	some signal in signals_of(finding)
	signal_set[signal]
}

is_blocker(finding) if {
	has_signal(finding, blocker_signals)
}

is_concern(finding) if {
	has_signal(finding, concern_signals)
}

known_category(finding) if {
	category_default[category_of(finding)]
}

# Precedencia: blocker > concern > categoría desconocida > default por categoría.
severity_for(finding) := "Blocker" if {
	is_blocker(finding)
}

severity_for(finding) := "Concern" if {
	not is_blocker(finding)
	is_concern(finding)
}

severity_for(finding) := "Concern" if {
	not is_blocker(finding)
	not is_concern(finding)
	not known_category(finding)
}

severity_for(finding) := category_default[category_of(finding)] if {
	not is_blocker(finding)
	not is_concern(finding)
	known_category(finding)
}

# Un hallazgo con severidad propuesta menor pero señal de Blocker queda escalado.
escalated(finding) if {
	severity_for(finding) == "Blocker"
	lower(object.get(finding, "severity", "")) != "blocker"
}

classified(finding) := object.union(finding, {"severity": severity_for(finding)})

blocking contains finding_id if {
	some finding in findings
	severity_for(finding) == "Blocker"
	finding_id := object.get(finding, "id", "sin-id")
}

counts := {
	"blocker": count([finding |
		some finding in findings
		severity_for(finding) == "Blocker"
	]),
	"concern": count([finding |
		some finding in findings
		severity_for(finding) == "Concern"
	]),
	"nit": count([finding |
		some finding in findings
		severity_for(finding) == "Nit"
	]),
}

# --- Pruebas de humo (opa test) ---------------------------------------------

test_secret_leak_is_blocker if {
	severity_for({"id": "F-01", "category": "security", "signals": ["secret_leak"]}) == "Blocker"
}

test_auth_bypass_escalates_over_category if {
	severity_for({"id": "F-02", "category": "tests", "signals": ["auth_bypass"]}) == "Blocker"
}

test_perf_regression_is_concern if {
	severity_for({"id": "F-03", "category": "performance", "signals": ["perf_regression"]}) == "Concern"
}

test_test_gap_is_concern if {
	severity_for({"id": "F-04", "category": "tests", "signals": ["test_gap"]}) == "Concern"
}

test_reuse_without_signal_is_nit if {
	severity_for({"id": "F-05", "category": "reuse", "signals": []}) == "Nit"
}

test_unknown_category_is_concern if {
	severity_for({"id": "F-06", "category": "desconocida", "signals": []}) == "Concern"
}

test_counts if {
	result := counts with input as {
		"findings": [
			{"id": "F-01", "category": "security", "signals": ["secret_leak"]},
			{"id": "F-02", "category": "performance", "signals": ["perf_regression"]},
			{"id": "F-03", "category": "reuse", "signals": []},
		],
	}
	result.blocker == 1
	result.concern == 1
	result.nit == 1
}
