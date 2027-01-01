"""Sign a qualified HamsterWeazle copy with the Mac release account's login keychain."""
import json
import os
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import sys
import time
import traceback
import uuid

JOBS = Path.home() / 'Library/Application Support/Mean Hamster Release Signing'
APP = 'HamsterWeazle.app'
TEAM = '5QVJU56D99'
IDENTITY = 'Developer ID Application: Mean Hamster Software, inc. (' + TEAM + ')'
PROFILE = 'MHS-Mac-Releases'


def private(path):
    assert path.resolve() == path and path.is_dir()
    assert path.stat().st_uid == os.getuid() and not path.stat().st_mode & 0o077


def worker():
    job = Path(__file__).resolve().parent
    assert job.parent == JOBS and re.fullmatch(r'hw-[a-f0-9]{32}', job.name)
    private(JOBS)
    private(job)
    sys.path.insert(0, str(job))
    import build_release as release
    request = json.loads((job/'request.json').read_text())
    assert release.digest(job/'request.json') == sys.argv[1]
    assert release.digest(job/'build_release.py') == request['builder']
    app = job/APP
    assert app.resolve() == app and release.inventory(app) == request['files']
    info = plistlib.loads((app/'Contents/Info.plist').read_bytes())
    assert info['CFBundleIdentifier'] == 'com.meanhamster.hamsterweazle'
    assert info['CFBundleExecutable'] == 'HamsterWeazle'
    assert info['CFBundleShortVersionString'] == request['version']
    cpu = {'osx-x64': 'x86_64', 'osx-arm64': 'arm64'}[request['rid']]
    assert subprocess.check_output(['/usr/bin/lipo', '-archs', app/'Contents/MacOS/HamsterWeazle']).decode().strip() == cpu

    def run(argv, log):
        with (job/log).open('w') as output:
            subprocess.run(argv, stdin=subprocess.DEVNULL, stdout=output, stderr=subprocess.STDOUT, check=True,
                           timeout=1500 if log == 'notary-result.json' else 180)
        return (job/log).read_text()

    # The profile is owned by the logged-in user. Never collect or save credentials.
    for attempt in range(60):
        ready = subprocess.run(['/usr/bin/xcrun', 'notarytool', 'history', '--keychain-profile', PROFILE],
                               stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                               stderr=subprocess.PIPE, timeout=45, text=True)
        if not ready.returncode:
            break
        (job/'profile-error.log').write_text(ready.stderr)
        if 'keychainLocked' not in ready.stderr and 'No Keychain password item' not in ready.stderr:
            raise RuntimeError('Profile check failed')
        time.sleep(10)
    else:
        raise RuntimeError('The release account keychain is locked')
    result = release.sign_app(job, app, IDENTITY, PROFILE, run)
    run(['/usr/bin/ditto', '-c', '-k', '--sequesterRsrc', '--keepParent', app, job/'signed.zip'], 'transport.log')
    return dict(notarization=result, sha256=release.digest(job/'signed.zip'), files=release.inventory(app))


def package(out, previous, qualification, identity, profile, run):
    from build_release import digest, inventory
    assert identity == IDENTITY and profile == PROFILE
    assert os.stat('/dev/console').st_uid == os.getuid()
    assert previous['app'] == str(out/APP) and previous['passed'] and qualification['passed']
    assert previous['bundleFiles'] == inventory(out/APP) and (out/APP).resolve() == out/APP
    JOBS.mkdir(mode=0o700, exist_ok=True)
    private(JOBS)
    job = JOBS/('hw-' + uuid.uuid4().hex)
    job.mkdir(mode=0o700)
    private(job)
    label = 'com.meanhamster.release-signing.' + job.name
    domain = 'gui/' + str(os.getuid())
    for name in ('build_release.py', 'sign_session.py'):
        shutil.copyfile(Path(__file__).with_name(name), job/name)
    shutil.copytree(out/APP, job/APP)
    assert inventory(job/APP) == previous['bundleFiles']
    request = dict(files=previous['bundleFiles'], version=previous['version'], rid=previous['rid'],
                   builder=digest(job/'build_release.py'))
    (job/'request.json').write_text(json.dumps(request))
    config = {'Label': label, 'RunAtLoad': True, 'LimitLoadToSessionType': 'Aqua',
              'EnvironmentVariables': {'TMPDIR': str(job)+'/'}, 'WorkingDirectory': str(job),
              'ProgramArguments': ['/usr/bin/python3', '-I', '-B', str(job/'sign_session.py'), digest(job/'request.json')],
              'StandardOutPath': str(job/'stdout.log'), 'StandardErrorPath': str(job/'stderr.log')}
    (job/'agent.plist').write_bytes(plistlib.dumps(config))
    (out/'signing-job.json').write_text(json.dumps(dict(job=job.name, label=label, worker=digest(job/'sign_session.py'))))
    subprocess.run(['/bin/launchctl', 'bootstrap', domain, job/'agent.plist'], check=True)
    for _ in range(1800):
        if (job/'result.json').is_file():
            break
        time.sleep(2)
    else:
        raise TimeoutError('Check signing job ' + job.name)
    subprocess.run(['/bin/launchctl', 'bootout', domain+'/'+label], check=True)
    result = json.loads((job/'result.json').read_text())
    assert result['passed'], result.get('error')
    assert result['notarization']['status'] == 'Accepted' and result['sha256'] == digest(job/'signed.zip')
    for name in ('notary-result.json', 'staple.log', 'staple-validate.log', 'gatekeeper.log', 'result.json'):
        shutil.copyfile(job/name, out/name)
    signed = out/'signed'
    signed.mkdir()
    run(['/usr/bin/ditto', '-x', '-k', job/'signed.zip', signed], 'signed-extract.log')
    app = signed/APP
    assert app.resolve() == app and inventory(app) == result['files']
    original = {v['path']: v for v in previous['bundleFiles']}
    current = {v['path']: v for v in result['files']}
    assert original.keys() <= current.keys()
    assert current.keys() - original.keys() <= {'Contents/_CodeSignature/CodeResources', 'Contents/CodeResources'}
    for path, item in original.items():
        if current[path] != item:
            assert Path(path).parent == Path('Contents/MacOS')
            assert path.endswith('.dylib') or Path(path).name in ('HamsterWeazle', 'createdump')
    run(['/usr/bin/codesign', '--verify', '--deep', '--strict', app], 'signature.log')
    detail = run(['/usr/bin/codesign', '-dv', '--verbose=4', app], 'identity.log')
    assert 'TeamIdentifier='+TEAM in detail and 'Authority='+IDENTITY in detail and 'Timestamp=' in detail
    run(['/usr/bin/xcrun', 'stapler', 'validate', app], 'signed-staple.log')
    run(['/usr/sbin/spctl', '--assess', '--type', 'execute', '--verbose=2', app], 'signed-gatekeeper.log')
    return app, result['notarization']


if __name__ == '__main__':
    os.umask(0o077)
    try:
        response = dict(passed=True, **worker())
    except Exception:
        response = dict(passed=False, error=traceback.format_exc())
    target = Path(__file__).resolve().with_name('result.tmp')
    target.write_text(json.dumps(response))
    target.replace(target.with_suffix('.json'))
