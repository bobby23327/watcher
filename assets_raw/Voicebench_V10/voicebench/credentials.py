"""Keys only in process environment or opt-in macOS Keychain. No plaintext persistence."""
import os, sys, subprocess
SERVICES={'OPENAI_API_KEY':'Voicebench.OpenAI','FISH_API_KEY':'Voicebench.Fish'}
def keychain_enabled():return sys.platform=='darwin' and os.environ.get('VOICEBENCH_USE_KEYCHAIN')=='1'
def valid(value):return bool(value and isinstance(value,str) and value.isascii() and len(value)<=4096 and all(33<=ord(x)<=126 for x in value))
def get(env):
    if env not in SERVICES:return ''
    t=os.environ.get(env,'').strip()
    if t:return t if valid(t) else ''
    if keychain_enabled():
        try:
            # Lookup only: no secret in command arguments, no stdout/stderr forwarding.
            r=subprocess.run(['/usr/bin/security','find-generic-password','-s',SERVICES[env],'-w'],capture_output=True,timeout=20,check=False)
            t=r.stdout.decode('utf-8').strip() if r.returncode==0 else ''
            return t if valid(t) else ''
        except (OSError,subprocess.TimeoutExpired,UnicodeError):pass
    return ''
def status():
    return {env:('environment' if valid(os.environ.get(env,'').strip()) else 'invalid_environment' if os.environ.get(env,'').strip() else 'keychain_on_demand' if keychain_enabled() else 'missing') for env in SERVICES}
