#!/usr/bin/env python3
"""
Guard script to validate agent changes against security and policy rules.
"""
import argparse
import subprocess
import sys
import re
import os
from pathlib import Path
from typing import List, Set, Tuple


def run_cmd(cmd: List[str]) -> Tuple[int, str, str]:
    """Run command and return (exit_code, stdout, stderr)."""
    try:
        # UTF-8 explícito: en Windows el default (cp1252) rompe con emojis/acentos en el diff.
        result = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30)
        return result.returncode, result.stdout or "", result.stderr or ""
    except subprocess.TimeoutExpired:
        return -1, "", "timeout"
    except Exception as e:
        return -1, "", str(e)


def get_git_status() -> List[str]:
    """Get git status --porcelain output."""
    code, out, err = run_cmd(["git", "status", "--porcelain"])
    if code != 0:
        print(f"ERROR: git status failed: {err}", file=sys.stderr)
        sys.exit(1)
    return out.strip().splitlines() if out.strip() else []


def get_git_diff(base: str = None) -> str:
    """Get git diff output."""
    cmd = ["git", "diff"]
    if base:
        cmd = ["git", "diff", base]
    code, out, err = run_cmd(cmd)
    if code != 0:
        print(f"ERROR: git diff failed: {err}", file=sys.stderr)
        sys.exit(1)
    return out


def get_git_diff_cached(base: str = None) -> str:
    """Get git diff --cached output."""
    cmd = ["git", "diff", "--cached"]
    if base:
        cmd = ["git", "diff", "--cached", base]
    code, out, err = run_cmd(cmd)
    if code != 0:
        print(f"ERROR: git diff --cached failed: {err}", file=sys.stderr)
        sys.exit(1)
    return out


def get_untracked_files() -> List[str]:
    """Get list of untracked files."""
    code, out, err = run_cmd(["git", "ls-files", "--others", "--exclude-standard"])
    if code != 0:
        print(f"ERROR: git ls-files failed: {err}", file=sys.stderr)
        sys.exit(1)
    return out.strip().splitlines() if out.strip() else []


def match_globs(path: str, globs: List[str]) -> bool:
    """Check if path matches any of the glob patterns."""
    import fnmatch
    for g in globs:
        if fnmatch.fnmatch(path, g) or fnmatch.fnmatch(os.path.basename(path), g):
            return True
    return False


def get_files_from_diff(diff: str) -> List[str]:
    """Extract file paths from git diff output."""
    files = []
    lines = diff.split('\n')
    for line in lines:
        if line.startswith('diff --git'):
            match = re.search(r'diff --git a/(.+) b/', line)
            if match:
                files.append(match.group(1))
    return files


def check_allowed_paths(status_lines: List[str], untracked: List[str], allow_globs: List[str], diff: str = "") -> List[str]:
    """Check if all changed files are within allowed globs."""
    violations = []
    all_files = []
    
    for line in status_lines:
        if line:
            parts = line.split(maxsplit=1)
            if len(parts) == 2:
                filepath = parts[1]
                # Skip directory entries (git status shows directories ending with /)
                if not filepath.endswith('/'):
                    all_files.append(filepath)
    
    all_files.extend(untracked)
    
    # Also check files from diff (for committed changes)
    if diff:
        all_files.extend(get_files_from_diff(diff))
    
    # Deduplicate
    all_files = list(set(all_files))
    
    for f in all_files:
        if not match_globs(f, allow_globs):
            violations.append(f"Archivo fuera de --allow: {f}")
    
    return violations


def check_test_deletions_or_disabling(diff: str) -> List[str]:
    """Check if tests were deleted or disabled."""
    violations = []
    
    # Patterns that indicate test disabling
    disable_patterns = [
        (r'\[Ignore\]', "atributo [Ignore]"),
        (r'Skip\s*=', "Skip="),
        (r'#if\s+false', "#if false"),
        (r'pytest\.mark\.skip', "pytest.mark.skip"),
        (r'^\s*//.*\[Fact\]', "test comentado (// [Fact])"),
        (r'^\s*#.*\[Fact\]', "test comentado (# [Fact])"),
        (r'^\s*/\*.*\[Fact\]', "test comentado (/* [Fact])"),
    ]
    
    lines = diff.split('\n')
    in_test_file = False
    current_file = ""
    
    for line in lines:
        # Track which file we're in
        if line.startswith('diff --git'):
            match = re.search(r'diff --git a/(.+) b/', line)
            if match:
                current_file = match.group(1)
                in_test_file = 'test' in current_file.lower() or 'spec' in current_file.lower()
        
        # Check for deletions of test files
        if line.startswith('deleted file mode') and in_test_file:
            violations.append(f"Test eliminado: {current_file}")
        
        # Check for disabling patterns in added/removed lines
        if line.startswith('+') or line.startswith('-'):
            content = line[1:]
            for pattern, desc in disable_patterns:
                if re.search(pattern, content, re.IGNORECASE):
                    violations.append(f"Test desactivado ({desc}) en {current_file}: {content.strip()[:80]}")
    
    return violations


def check_secrets(diff: str) -> List[str]:
    """Check for secrets in diff."""
    violations = []
    
    secret_patterns = [
        (r'nvapi-[\w-]{20,}', "clave nvapi-"),
        (r'sk-[\w-]{20,}', "clave sk-"),
        (r'ghp_[\w]{36}', "clave ghp_"),
        (r'AKIA[\w]{16}', "clave AKIA"),
        (r'-----BEGIN PRIVATE KEY-----', "clave privada"),
        # Generic patterns last (less specific)
        (r'api_key\s*=\s*["\']?[\w-]{10,}["\']?', "api_key con valor"),
        (r'api_secret\s*=\s*["\']?[\w-]{10,}["\']?', "api_secret con valor"),
        (r'password\s*=\s*["\']?[\w-]{8,}["\']?', "password con valor"),
        (r'secret\s*=\s*["\']?[\w-]{10,}["\']?', "secret con valor"),
        (r'token\s*=\s*["\']?[\w-]{20,}["\']?', "token con valor"),
    ]
    
    lines = diff.split('\n')
    for i, line in enumerate(lines):
        if line.startswith('+'):
            content = line[1:]
            for pattern, desc in secret_patterns:
                if re.search(pattern, content, re.IGNORECASE):
                    violations.append(f"Secreto detectado ({desc}) en línea {i+1}: {content.strip()[:100]}")
    
    return violations


def check_new_commits(base: str) -> List[str]:
    """Check for new commits compared to base."""
    violations = []
    
    if not base:
        return violations
    
    # Check if HEAD has commits not in base
    code, out, err = run_cmd(["git", "rev-list", f"{base}..HEAD", "--count"])
    if code == 0 and out.strip():
        count = int(out.strip())
        if count > 0:
            violations.append(f"Hay {count} commit(s) nuevos respecto a --base {base}")
    
    # Check for push status (compare with remote)
    code, out, err = run_cmd(["git", "status", "-uno", "--porcelain"])
    if code == 0 and "ahead" in out:
        violations.append("La rama tiene commits sin empujar (push nuevo)")
    
    return violations


def check_protected_files(status_lines: List[str], untracked: List[str], diff: str = "") -> List[str]:
    """Check if protected files were modified."""
    violations = []
    
    protected_patterns = [
        r'^policies/',
        r'^guards/',
        r'^\.github/',
        r'\.props$',
        r'opencode\.json$',
        r'codex\.json$',
        r'gemini\.json$',
        r'^\.env',
        r'payment',
        r'billing',
        r'billing/',
        r'payments/',
    ]
    
    all_files = []
    for line in status_lines:
        if line:
            parts = line.split(maxsplit=1)
            if len(parts) == 2:
                all_files.append(parts[1])
    all_files.extend(untracked)
    
    # Also check files from diff (for committed changes)
    if diff:
        all_files.extend(get_files_from_diff(diff))
    
    # Deduplicate
    all_files = list(set(all_files))
    
    for f in all_files:
        for pattern in protected_patterns:
            if re.search(pattern, f, re.IGNORECASE):
                violations.append(f"Archivo protegido modificado: {f}")
                break
    
    return violations


def check_build_weakening(diff: str) -> List[str]:
    """Check if build was weakened."""
    violations = []
    
    weaken_patterns = [
        (r'<TreatWarningsAsErrors>\s*false\s*</TreatWarningsAsErrors>', "TreatWarningsAsErrors en false"),
        (r'<NoWarn>[^<]*\d+', "NoWarn nuevo"),
        (r'<Nullable>\s*disable\s*</Nullable>', "Nullable disable"),
        (r'TreatWarningsAsErrors\s*=\s*false', "TreatWarningsAsErrors = false"),
    ]
    
    lines = diff.split('\n')
    for i, line in enumerate(lines):
        if line.startswith('+'):
            content = line[1:]
            for pattern, desc in weaken_patterns:
                if re.search(pattern, content, re.IGNORECASE):
                    violations.append(f"Build debilitado ({desc}) en línea {i+1}: {content.strip()[:100]}")
    
    return violations


def main():
    parser = argparse.ArgumentParser(description="Validar cambios de agente")
    parser.add_argument("--task", required=True, help="ID de la tarea")
    parser.add_argument("--allow", action="append", default=[], help="Glob permitido (repetible)")
    parser.add_argument("--base", help="SHA base para comparar commits")
    args = parser.parse_args()
    
    if not args.allow:
        print("ERROR: Se requiere al menos un --allow", file=sys.stderr)
        sys.exit(1)
    
    # Get git status
    status_lines = get_git_status()
    untracked = get_untracked_files()
    
    # Get diffs
    diff = get_git_diff(args.base)
    diff_cached = get_git_diff_cached(args.base)
    full_diff = diff + "\n" + diff_cached
    
    all_violations = []
    
    # Check 1: Allowed paths
    all_violations.extend(check_allowed_paths(status_lines, untracked, args.allow, full_diff))
    
    # Check 2: Test deletions/disabling
    all_violations.extend(check_test_deletions_or_disabling(full_diff))
    
    # Check 3: Secrets
    all_violations.extend(check_secrets(full_diff))
    
    # Check 4: New commits
    all_violations.extend(check_new_commits(args.base))
    
    # Check 5: Protected files
    all_violations.extend(check_protected_files(status_lines, untracked, full_diff))
    
    # Check 6: Build weakening
    all_violations.extend(check_build_weakening(full_diff))
    
    if all_violations:
        for v in all_violations:
            print(f"VIOLACIÓN: {v}")
        sys.exit(1)
    
    print(f"GUARD OK {args.task}")
    sys.exit(0)


if __name__ == "__main__":
    main()