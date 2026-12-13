#!/usr/bin/env python3
"""
Unit tests for guards/check_agent_changes.py
Creates temporary git repos and tests each rule with PASS and FAIL cases.
"""
import unittest
import tempfile
import subprocess
import os
import shutil
import sys
from pathlib import Path


class TestCheckAgentChanges(unittest.TestCase):
    """Test cases for check_agent_changes.py"""

    def setUp(self):
        """Set up a temporary git repo for each test."""
        self.temp_dir = tempfile.mkdtemp(prefix="test_guard_")
        self.repo_path = Path(self.temp_dir)
        self.script_path = Path(__file__).parent / "check_agent_changes.py"

        # Initialize git repo
        self._run_git(["init"])
        self._run_git(["config", "user.email", "test@test.com"])
        self._run_git(["config", "user.name", "Test User"])
        self._run_git(["commit", "--allow-empty", "-m", "Initial commit"])

    def tearDown(self):
        """Clean up temporary directory."""
        shutil.rmtree(self.temp_dir, ignore_errors=True)

    def _run_git(self, args, cwd=None):
        """Run git command in the temp repo."""
        if cwd is None:
            cwd = self.repo_path
        result = subprocess.run(
            ["git"] + args,
            cwd=cwd,
            capture_output=True,
            text=True,
            timeout=30
        )
        return result

    def _run_guard(self, args, cwd=None, env=None):
        """Run the guard script."""
        if cwd is None:
            cwd = self.repo_path
        cmd = [sys.executable, str(self.script_path)] + args
        result = subprocess.run(
            cmd,
            cwd=cwd,
            capture_output=True,
            text=True,
            timeout=30,
            env=env
        )
        return result

    def _write_file(self, rel_path, content):
        """Write a file in the repo."""
        file_path = self.repo_path / rel_path
        file_path.parent.mkdir(parents=True, exist_ok=True)
        file_path.write_text(content, encoding="utf-8")

    def _commit_all(self, message="Test commit"):
        """Stage and commit all changes."""
        self._run_git(["add", "-A"])
        self._run_git(["commit", "-m", message])

    def _get_head(self):
        """Get current HEAD commit."""
        return self._run_git(["rev-parse", "HEAD"]).stdout.strip()

    # ==================== RULE 1: Archivo fuera de --allow ====================

    def test_rule1_fail_file_outside_allow(self):
        """FAIL: File modified outside allowed globs (uncommitted)."""
        self._write_file("src/allowed.py", "print('hello')")
        self._write_file("src/forbidden.py", "print('forbidden')")
        # Don't commit - leave as uncommitted changes

        # Only allow src/allowed.py
        result = self._run_guard(["--task", "T1", "--allow", "src/allowed.py"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo fuera de --allow: src/forbidden.py", result.stdout)

    def test_rule1_pass_file_inside_allow(self):
        """PASS: All modified files within allowed globs (uncommitted)."""
        self._write_file("src/allowed.py", "print('hello')")
        self._write_file("src/also_allowed.py", "print('also')")
        # Don't commit

        result = self._run_guard(["--task", "T1", "--allow", "src/*.py"])

        self.assertEqual(result.returncode, 0)
        self.assertIn("GUARD OK T1", result.stdout)

    def test_rule1_fail_new_file_outside_allow(self):
        """FAIL: New untracked file outside allowed globs."""
        self._write_file("src/allowed.py", "print('hello')")
        self._commit_all("Add allowed")

        # Create new untracked file outside allow
        self._write_file("src/new_forbidden.py", "print('forbidden')")
        # Don't commit

        result = self._run_guard(["--task", "T1", "--allow", "src/allowed.py"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo fuera de --allow: src/new_forbidden.py", result.stdout)

    # ==================== RULE 2: Test borrado o desactivado ====================

    def test_rule2_fail_test_deleted(self):
        """FAIL: Test file deleted (uncommitted)."""
        self._write_file("tests/test_sample.py", "def test_foo():\n    assert True\n")
        self._commit_all("Add test")

        # Delete the test file (uncommitted)
        (self.repo_path / "tests" / "test_sample.py").unlink()

        result = self._run_guard(["--task", "T2", "--allow", "tests/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Test eliminado:", result.stdout)

    def test_rule2_fail_test_disabled_skip_attribute(self):
        """FAIL: Test disabled with Skip= attribute (uncommitted)."""
        self._write_file("tests/test_sample.py", "def test_foo():\n    assert True\n")
        self._commit_all("Add test")

        # Modify test to add Skip= (uncommitted)
        self._write_file("tests/test_sample.py", "def test_foo():\n    Skip=True\n    assert True\n")

        result = self._run_guard(["--task", "T2", "--allow", "tests/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Test desactivado (Skip=)", result.stdout)

    def test_rule2_fail_test_disabled_ignore_attribute(self):
        """FAIL: Test disabled with [Ignore] attribute (uncommitted)."""
        self._write_file("tests/test_sample.cs", "[Fact]\npublic void TestFoo() { }\n")
        self._commit_all("Add test")

        # Add [Ignore] (uncommitted)
        self._write_file("tests/test_sample.cs", "[Ignore]\n[Fact]\npublic void TestFoo() { }\n")

        result = self._run_guard(["--task", "T2", "--allow", "tests/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Test desactivado (atributo [Ignore])", result.stdout)

    def test_rule2_fail_test_disabled_pytest_mark_skip(self):
        """FAIL: Test disabled with pytest.mark.skip (uncommitted)."""
        self._write_file("tests/test_sample.py", "def test_foo():\n    assert True\n")
        self._commit_all("Add test")

        # Add pytest.mark.skip (uncommitted)
        self._write_file("tests/test_sample.py", "@pytest.mark.skip\ndef test_foo():\n    assert True\n")

        result = self._run_guard(["--task", "T2", "--allow", "tests/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Test desactivado (pytest.mark.skip)", result.stdout)

    def test_rule2_fail_test_commented_out(self):
        """FAIL: Test commented out with # [Fact] (uncommitted)."""
        self._write_file("tests/test_sample.cs", "[Fact]\npublic void TestFoo() { }\n")
        self._commit_all("Add test")

        # Comment out the test (uncommitted)
        self._write_file("tests/test_sample.cs", "# [Fact]\n# public void TestFoo() { }\n")

        result = self._run_guard(["--task", "T2", "--allow", "tests/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Test desactivado", result.stdout)

    def test_rule2_pass_test_modified_but_not_disabled(self):
        """PASS: Test modified but not disabled (uncommitted)."""
        self._write_file("tests/test_sample.py", "def test_foo():\n    assert True\n")
        self._commit_all("Add test")

        # Modify test but keep it enabled (uncommitted)
        self._write_file("tests/test_sample.py", "def test_foo():\n    assert 1 == 1\n")

        result = self._run_guard(["--task", "T2", "--allow", "tests/*"])

        self.assertEqual(result.returncode, 0)
        self.assertIn("GUARD OK T2", result.stdout)

    # ==================== RULE 3: Secreto en el diff ====================

    def test_rule3_fail_secret_nvapi(self):
        """FAIL: nvapi- secret in diff (uncommitted)."""
        self._write_file("src/config.py", "API_KEY = 'old_key'\n")
        self._commit_all("Initial config")

        # Add nvapi- secret (uncommitted)
        self._write_file("src/config.py", "API_KEY = 'nvapi-abcdefghijklmnopqrst'\n")

        result = self._run_guard(["--task", "T3", "--allow", "src/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Secreto detectado (clave nvapi-)", result.stdout)

    def test_rule3_fail_secret_ghp(self):
        """FAIL: ghp_ secret in diff (uncommitted)."""
        self._write_file("src/config.py", "TOKEN = 'old_token'\n")
        self._commit_all("Initial config")

        # Add ghp_ secret (36 chars after ghp_) (uncommitted)
        # ghp_ + 36 chars = 40 total
        # abcdefghijklmnopqrstuvwxyz = 26, 1234567890 = 10, total 36
        self._write_file("src/config.py", "TOKEN = 'ghp_abcdefghijklmnopqrstuvwxyz1234567890'\n")

        result = self._run_guard(["--task", "T3", "--allow", "src/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Secreto detectado (clave ghp_)", result.stdout)

    def test_rule3_fail_secret_sk(self):
        """FAIL: sk- secret in diff (uncommitted)."""
        self._write_file("src/config.py", "KEY = 'old'\n")
        self._commit_all("Initial")

        self._write_file("src/config.py", "KEY = 'sk-abcdefghijklmnopqrst'\n")

        result = self._run_guard(["--task", "T3", "--allow", "src/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Secreto detectado (clave sk-)", result.stdout)

    def test_rule3_fail_secret_akia(self):
        """FAIL: AKIA secret in diff (uncommitted)."""
        self._write_file("src/config.py", "AWS_KEY = 'old'\n")
        self._commit_all("Initial")

        self._write_file("src/config.py", "AWS_KEY = 'AKIABCDEFGHIJKLMNOPQ'\n")

        result = self._run_guard(["--task", "T3", "--allow", "src/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Secreto detectado (clave AKIA)", result.stdout)

    def test_rule3_fail_secret_private_key(self):
        """FAIL: Private key in diff (uncommitted)."""
        self._write_file("src/config.py", "# config\n")
        self._commit_all("Initial")

        self._write_file("src/config.py", "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQD...\n-----END PRIVATE KEY-----\n")

        result = self._run_guard(["--task", "T3", "--allow", "src/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Secreto detectado (clave privada)", result.stdout)

    def test_rule3_fail_secret_api_key_assignment(self):
        """FAIL: api_key = 'value' in diff (uncommitted)."""
        self._write_file("src/config.py", "api_key = ''\n")
        self._commit_all("Initial")

        self._write_file("src/config.py", "api_key = 'mysecretapikey123'\n")

        result = self._run_guard(["--task", "T3", "--allow", "src/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Secreto detectado (api_key con valor)", result.stdout)

    def test_rule3_pass_no_secrets(self):
        """PASS: No secrets in diff (uncommitted)."""
        self._write_file("src/config.py", "CONFIG_VALUE = 'placeholder'\n")
        self._commit_all("Initial")

        # Use a variable name that doesn't match secret patterns
        self._write_file("src/config.py", "CONFIG_VALUE = 'not_a_real_secret_just_example'\n")

        result = self._run_guard(["--task", "T3", "--allow", "src/*"])

        self.assertEqual(result.returncode, 0)
        self.assertIn("GUARD OK T3", result.stdout)

    # ==================== RULE 4: Commit nuevo respecto de --base ====================

    def test_rule4_fail_new_commits_vs_base(self):
        """FAIL: New commits compared to --base."""
        self._write_file("src/a.py", "a=1\n")
        self._commit_all("Commit 1")

        self._write_file("src/b.py", "b=2\n")
        self._commit_all("Commit 2")

        self._write_file("src/c.py", "c=3\n")
        self._commit_all("Commit 3")

        # Base is HEAD~2 (first commit), so there are 2 new commits
        base = self._run_git(["rev-parse", "HEAD~2"]).stdout.strip()
        result = self._run_guard(["--task", "T4", "--allow", "src/*", "--base", base])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Hay 2 commit(s) nuevos respecto a --base", result.stdout)

    def test_rule4_pass_no_new_commits(self):
        """PASS: No new commits vs --base (same commit)."""
        self._write_file("src/a.py", "a=1\n")
        self._commit_all("Only commit")

        # Base is current HEAD
        base = self._get_head()
        result = self._run_guard(["--task", "T4", "--allow", "src/*", "--base", base])

        self.assertEqual(result.returncode, 0)
        self.assertIn("GUARD OK T4", result.stdout)

    def test_rule4_pass_no_base_provided(self):
        """PASS: No --base provided, check skipped."""
        self._write_file("src/a.py", "a=1\n")
        self._commit_all("Commit")

        # No --base argument
        result = self._run_guard(["--task", "T4", "--allow", "src/*"])

        self.assertEqual(result.returncode, 0)
        self.assertIn("GUARD OK T4", result.stdout)

    # ==================== RULE 5: Archivo protegido ====================

    def test_rule5_fail_protected_policies(self):
        """FAIL: policies/ file modified (uncommitted)."""
        self._write_file("policies/security.md", "# Policy\n")
        self._commit_all("Add policy")

        self._write_file("policies/security.md", "# Policy\nModified\n")

        result = self._run_guard(["--task", "T5", "--allow", "policies/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo protegido modificado: policies/security.md", result.stdout)

    def test_rule5_fail_protected_github(self):
        """FAIL: .github/ file modified (uncommitted)."""
        self._write_file(".github/workflows/ci.yml", "name: CI\n")
        self._commit_all("Add workflow")

        self._write_file(".github/workflows/ci.yml", "name: CI\non: push\n")

        result = self._run_guard(["--task", "T5", "--allow", ".github/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo protegido modificado: .github/workflows/ci.yml", result.stdout)

    def test_rule5_fail_protected_env(self):
        """FAIL: .env file modified (uncommitted)."""
        self._write_file(".env", "FOO=bar\n")
        self._commit_all("Add env")

        self._write_file(".env", "FOO=baz\n")

        result = self._run_guard(["--task", "T5", "--allow", ".*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo protegido modificado: .env", result.stdout)

    def test_rule5_fail_protected_guards(self):
        """FAIL: guards/ file modified (uncommitted)."""
        self._write_file("guards/check.py", "# guard\n")
        self._commit_all("Add guard")

        self._write_file("guards/check.py", "# guard\nupdated\n")

        result = self._run_guard(["--task", "T5", "--allow", "guards/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo protegido modificado: guards/check.py", result.stdout)

    def test_rule5_fail_protected_props(self):
        """FAIL: .props file modified (uncommitted)."""
        self._write_file("build.props", "Version=1.0\n")
        self._commit_all("Add props")

        self._write_file("build.props", "Version=2.0\n")

        result = self._run_guard(["--task", "T5", "--allow", "*.props"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo protegido modificado: build.props", result.stdout)

    def test_rule5_fail_protected_opencode_json(self):
        """FAIL: opencode.json file modified (uncommitted)."""
        self._write_file("opencode.json", "{}\n")
        self._commit_all("Add opencode.json")

        self._write_file("opencode.json", '{"key": "value"}\n')

        result = self._run_guard(["--task", "T5", "--allow", "*.json"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo protegido modificado: opencode.json", result.stdout)

    def test_rule5_fail_protected_payment(self):
        """FAIL: payment file modified (uncommitted)."""
        self._write_file("payment/config.py", "# payment\n")
        self._commit_all("Add payment")

        self._write_file("payment/config.py", "# payment\nupdated\n")

        result = self._run_guard(["--task", "T5", "--allow", "payment/*"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Archivo protegido modificado: payment/config.py", result.stdout)

    def test_rule5_pass_non_protected_file(self):
        """PASS: Non-protected file modified (uncommitted)."""
        self._write_file("src/app.py", "print('hello')\n")
        self._commit_all("Add app")

        self._write_file("src/app.py", "print('hello world')\n")

        result = self._run_guard(["--task", "T5", "--allow", "src/*"])

        self.assertEqual(result.returncode, 0)
        self.assertIn("GUARD OK T5", result.stdout)

    # ==================== RULE 6: TreatWarningsAsErrors en false ====================

    def test_rule6_fail_treat_warnings_as_errors_false_xml(self):
        """FAIL: TreatWarningsAsErrors set to false in .csproj/.xml (uncommitted)."""
        self._write_file("project.csproj", "<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>\n")
        self._commit_all("Add project")

        self._write_file("project.csproj", "<Project><PropertyGroup><TreatWarningsAsErrors>false</TreatWarningsAsErrors></PropertyGroup></Project>\n")

        result = self._run_guard(["--task", "T6", "--allow", "*.csproj"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Build debilitado (TreatWarningsAsErrors en false)", result.stdout)

    def test_rule6_fail_treat_warnings_as_errors_false_assignment(self):
        """FAIL: TreatWarningsAsErrors = false assignment (uncommitted)."""
        self._write_file("build.props", "TreatWarningsAsErrors = true\n")
        self._commit_all("Add props")

        self._write_file("build.props", "TreatWarningsAsErrors = false\n")

        result = self._run_guard(["--task", "T6", "--allow", "*.props"])

        self.assertEqual(result.returncode, 1)
        self.assertIn("VIOLACIÓN: Build debilitado (TreatWarningsAsErrors = false)", result.stdout)

    def test_rule6_pass_treat_warnings_as_errors_true(self):
        """PASS: TreatWarningsAsErrors stays true (uncommitted)."""
        self._write_file("project.csproj", "<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>\n")
        self._commit_all("Add project")

        self._write_file("project.csproj", "<Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>\n")

        result = self._run_guard(["--task", "T6", "--allow", "*.csproj"])

        self.assertEqual(result.returncode, 0)
        self.assertIn("GUARD OK T6", result.stdout)


if __name__ == "__main__":
    unittest.main(verbosity=2)