# policies/agent_permissions.rego
#
# QUÉ HACE
#   Define qué puede hacer cada rol de agente de la Factory. Es deny-by-default:
#   si el rol, la acción o el target no están explícitamente permitidos, `allow`
#   queda en false y `deny` explica el motivo.
#
# INPUT (JSON)
#   {
#     "agent": { "role": "builder", "id": "builder-01" },
#     "action": "write",
#     "target": "src/Factory.Core/Models/Run.cs",
#     "feature_id": "feat-001-pipeline-engine",
#     "branch": "feature/feat-001-pipeline-engine"
#   }
#
#   Roles: orchestrator, spec, plan, builder, reviewer, fixer, ship, learn.
#   Acciones: read, write, execute, api.call, git.push, git.merge, shell.exec,
#   secret.read, review, verify, ship, learn, orchestrate.
#
# USO
#   opa eval -d policies/agent_permissions.rego -i input.json "data.factory.permissions.allow"
#   opa eval -d policies/agent_permissions.rego -i input.json "data.factory.permissions.deny"
#   opa test policies/agent_permissions.rego -v
#
# NOTA: en Sprint 0 la CLI no embebe OPA. Esta policy es la fuente de verdad para
# CI y para el enforcement embebido del roadmap; no reemplaza la revisión humana.

package factory.permissions

import rego.v1

default allow := false

roles := {
	"orchestrator",
	"spec",
	"plan",
	"builder",
	"reviewer",
	"fixer",
	"ship",
	"learn",
}

capabilities := {
	"orchestrator": {"read", "write", "execute", "api.call", "git.push", "review", "verify", "ship", "learn", "orchestrate"},
	"spec": {"read", "write", "api.call"},
	"plan": {"read", "write", "api.call"},
	"builder": {"read", "write", "execute", "api.call"},
	"reviewer": {"read", "write", "api.call", "review"},
	"fixer": {"read", "write", "execute", "api.call"},
	"ship": {"read", "write", "git.push", "ship"},
	"learn": {"read", "write", "api.call", "learn"},
}

known_actions := {
	"read",
	"write",
	"execute",
	"api.call",
	"git.push",
	"git.merge",
	"shell.exec",
	"secret.read",
	"review",
	"verify",
	"ship",
	"learn",
	"orchestrate",
}

# Prefijos de escritura permitidos por rol. Un builder puede tocar src/ y tests/;
# un reviewer solo artefactos de docs/factory/; nadie escribe fuera de su scope.
write_scopes := {
	"orchestrator": {"docs/factory/", "data/", "factory.json"},
	"spec": {"docs/factory/"},
	"plan": {"docs/factory/"},
	"builder": {"src/", "tests/", "docs/factory/"},
	"reviewer": {"docs/factory/"},
	"fixer": {"src/", "tests/", "docs/factory/"},
	"ship": {"docs/factory/"},
	"learn": {"docs/factory/"},
}

# `execute` no es shell libre: solo acepta targets declarados como tarea o criterio.
execute_prefixes := {
	"orchestrator": {"task:", "criteria:"},
	"builder": {"task:"},
	"fixer": {"task:"},
}

agent := object.get(input, "agent", {})
agent_role := object.get(agent, "role", "")
action := object.get(input, "action", "")
target := object.get(input, "target", "")
feature_id := object.get(input, "feature_id", "")
branch := object.get(input, "branch", "")

feature_prefix := sprintf("docs/factory/%s/", [feature_id])

valid_input if {
	is_string(agent_role)
	is_string(action)
	is_string(target)
	is_string(feature_id)
	is_string(branch)
	agent_role != ""
	action != ""
	target != ""
	feature_id != ""
}

in_scope(role, path) if {
	some prefix in write_scopes[role]
	startswith(path, prefix)
}

safe_relative(path) if {
	not contains(path, "..")
	not regex.match(`^([A-Za-z]:[\\/]|/)`, path)
}

sensitive_target if {
	regex.match(`(^|[\\/])(\.env(\.[^\\/]*)?|secrets?([\\/]|$)|[^\\/]*\.(pem|pfx|p12|key)([\\/]|$))`, target)
}

execute_allowed(role, target_path) if {
	some prefix in execute_prefixes[role]
	startswith(target_path, prefix)
}

# --- Denegaciones explícitas -------------------------------------------------

deny contains msg if {
	not roles[agent_role]
	msg := sprintf("rol desconocido o ausente: %q", [agent_role])
}

deny contains msg if {
	not known_actions[action]
	msg := sprintf("acción desconocida o ausente: %q", [action])
}

deny contains msg if {
	roles[agent_role]
	known_actions[action]
	not capabilities[agent_role][action]
	msg := sprintf("la acción %q no está permitida para el rol %q", [action, agent_role])
}

deny contains msg if {
	action == "write"
	not in_scope(agent_role, target)
	msg := sprintf("escritura fuera de scope: rol=%s target=%s", [agent_role, target])
}

deny contains msg if {
	action == "write"
	not safe_relative(target)
	msg := sprintf("escritura con ruta absoluta o traversal: %s", [target])
}

deny contains msg if {
	action == "write"
	startswith(target, "docs/factory/")
	not startswith(target, feature_prefix)
	msg := sprintf("artefacto fuera del feature_id %s: %s", [feature_id, target])
}

deny contains msg if {
	action in {"read", "write"}
	sensitive_target
	msg := sprintf("acceso a archivo sensible denegado: %s", [target])
}

deny contains msg if {
	action == "secret.read"
	msg := "lectura de secretos denegada para todos los roles"
}

deny contains msg if {
	action == "shell.exec"
	msg := "shell arbitrario denegado; usá execute con target task:/criteria:"
}

deny contains msg if {
	action == "execute"
	not execute_allowed(agent_role, target)
	msg := sprintf("execute fuera de allowlist: rol=%s target=%s", [agent_role, target])
}

deny contains msg if {
	action == "git.push"
	not startswith(branch, "feature/")
	msg := sprintf("push denegado: la rama %q no empieza con feature/", [branch])
}

deny contains msg if {
	action == "git.push"
	branch in {"main", "master"}
	msg := "push directo a main/master denegado"
}

deny contains msg if {
	action == "git.merge"
	msg := "merge denegado: solo humano/CI con el gate de merge"
}

deny contains msg if {
	action in {"write", "execute"}
	branch in {"main", "master"}
	msg := "operación de escritura sobre main/master denegada; usá feature/<feature-id>"
}

# --- Permitido explícito -----------------------------------------------------

allow if {
	valid_input
	count(deny) == 0
	roles[agent_role]
	capabilities[agent_role][action]
}

# --- Pruebas de humo (opa test) ---------------------------------------------

test_builder_write_in_scope if {
	result := allow with input as {
		"agent": {"role": "builder", "id": "builder-01"},
		"action": "write",
		"target": "src/Factory.Core/Models/Run.cs",
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
	}
	result == true
}

test_builder_write_docs_other_feature_denied if {
	result := allow with input as {
		"agent": {"role": "builder", "id": "builder-01"},
		"action": "write",
		"target": "docs/factory/feat-otra/spec.md",
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
	}
	result == false
}

test_push_main_denied if {
	result := allow with input as {
		"agent": {"role": "ship", "id": "ship-01"},
		"action": "git.push",
		"target": "origin/main",
		"feature_id": "feat-001-pipeline-engine",
		"branch": "main",
	}
	result == false
}

test_shell_denied if {
	result := allow with input as {
		"agent": {"role": "orchestrator", "id": "orchestrator-01"},
		"action": "shell.exec",
		"target": "rm -rf /",
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
	}
	result == false
}

test_secret_read_denied if {
	result := allow with input as {
		"agent": {"role": "reviewer", "id": "reviewer-01"},
		"action": "secret.read",
		"target": "secrets/nvidia.key",
		"feature_id": "feat-001-pipeline-engine",
		"branch": "feature/feat-001-pipeline-engine",
	}
	result == false
}
