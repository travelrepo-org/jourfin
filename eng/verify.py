#!/usr/bin/env python3
# Checks license files, font hashes, release notes and the dependency audit. Kept in step with Jourfold's eng/verify.py.
from pathlib import Path
import subprocess,json,sys,os
root=Path(__file__).resolve().parents[1]
for required in ['LICENSE','THIRD_PARTY_NOTICES.md','docs/development.md','docs/PROJECT_FORMAT.md','docs/RELEASES.md']:
 assert (root/required).is_file(),required
if (root/'assets/fonts/manifest.json').exists():
 import hashlib
 for name,meta in json.loads((root/'assets/fonts/manifest.json').read_text()).items():assert hashlib.sha256((root/'assets/fonts'/name).read_bytes()).hexdigest()==meta['sha256'],name
output=subprocess.check_output([os.environ.get('DOTNET','dotnet'),'list','package','--vulnerable','--include-transitive','--format','json'],cwd=root,text=True)
report=json.loads(output[output.index('{'):]);(root/'artifacts').mkdir(exist_ok=True);(root/'artifacts/dependency-audit.json').write_text(json.dumps(report,indent=2)+'\n')
issues=[]
for project in report.get('projects',[]):
 for framework in project.get('frameworks',[]):
  for package in framework.get('topLevelPackages',[])+framework.get('transitivePackages',[]):
   if package.get('vulnerabilities'):issues.append(package['id'])
if issues:raise SystemExit('Vulnerable packages: '+', '.join(issues))
# Release notes valid and CHANGELOG.md generated from them. The current version may still lack its notes: they come
# with the release pull request, and the release workflow requires them (docs/RELEASES.md §1). Needs PyYAML.
if subprocess.run([sys.executable,str(root/'eng'/'changelog.py'),'--check','--unreleased']+(['--github'] if os.environ.get('GITHUB_ACTIONS') else [])).returncode!=0:raise SystemExit('Release notes or CHANGELOG.md need attention, see above.')
print('License files, font hashes, release notes and dependency audit passed.')
