import array
import json
import os
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from pathlib import Path
from threading import Event
from unittest.mock import patch

from voicebench import audio, providers, quick, quick_project, quick_sheet
from voicebench.data_lock import DataDirectoryBusyError, acquire_data_lock


SHEET = ('text_key,cue_idx,cast_batch,speaker_zh,en_script_directed,zh_CN_script,target_wav_en,target_wav_zh,transmission_id\n'
         'cue_a,1,A,莱娜,[urgent] Open the _door_.,开门。,res://en/radio.wav,res://zh/radio.wav,radio\n'
         'cue_b,2,B,守望员,Wait for me.,等我。,res://en/radio.wav,res://zh/radio.wav,radio\n').encode('utf-8-sig')
WAV = audio.encode(24000, 1, array.array('h', [1500] * 200))


class QuickRecordingTest(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.default = self.root / 'default.csv'
        self.project = quick_project.Project(self.root, self.default)
        self.project.import_sheet(SHEET)

    def test_csv_defaults_are_language_specific(self):
        cues = quick_sheet.read(SHEET)
        self.assertEqual(cues['en/cue_a']['text'], 'Open the door.')
        self.assertNotIn('direction', cues['en/cue_a'])
        self.assertIn('Wait for me.', cues['en/cue_a']['context'])
        self.assertIn('等我。', cues['zh-CN/cue_a']['context'])
        self.assertNotIn('Wait for me.', cues['zh-CN/cue_a']['context'])
        self.assertNotEqual(cues['en/cue_a']['file'], cues['en/cue_b']['file'])

    def test_generation_snapshots_context_and_restores_outputs(self):
        self.project.update({'model': providers.LIVE_MODELS[-1], 'guidance': '干声', 'cast': 'A', 'voice': 'ash'})
        self.project.update({'cue': 'en/cue_a', 'direction': '轻声', 'context': '他在门后。'})
        secrets = {'OPENAI_API_KEY': ''}
        with patch.dict(os.environ, secrets), patch('voicebench.providers.live', return_value=(WAV, {})) as generate:
            with self.project.lock:
                self.project.key = ''
            with self.assertRaisesRegex(ValueError, 'OpenAI API Key'):
                self.project.start(['en/cue_a'], '')
            self.project.start(['en/cue_a', 'zh-CN/cue_a'], 'test-key')
            self.wait_for_batch()
        english = next(call.args for call in generate.call_args_list if call.args[0]['text'] == 'Open the door.')
        session = providers.live_start_event(english[0])['session']
        self.assertEqual(english[1], 'test-key')
        self.assertEqual(session['audio']['output']['voice'], 'ash')
        self.assertEqual(session['model'], providers.LIVE_MODELS[-1])
        self.assertIn('干声', session['instructions'])
        self.assertNotIn('轻声', session['instructions'])
        self.assertNotIn('urgent', session['instructions'])
        self.assertIn('他在门后。', session['instructions'])
        self.assertNotIn('他在门后。', json.dumps(session['input'], ensure_ascii=False))
        reloaded = quick_project.Project(self.root, self.default)
        self.assertEqual(reloaded.results()['files'].keys(), {'en/cue_a', 'zh-CN/cue_a'})
        self.assertEqual(reloaded.audio_path('en/cue_a').read_bytes(), WAV)
        self.assertEqual(reloaded.settings['cues']['en/cue_a']['context'], '他在门后。')
        self.assertNotIn('test-key', reloaded.settings_path.read_text(encoding='utf-8'))

    def test_saved_cue_settings_keep_context_only(self):
        legacy = {'en/cue_a': {'direction': '轻声', 'context': ''}, 'en/cue_b': {'direction': '兴奋'}}
        self.project.settings_path.write_text(json.dumps({'cues': legacy}), encoding='utf-8')
        reopened = quick_project.Project(self.root, self.default)
        self.assertEqual(reopened.settings['cues'], {'en/cue_a': {'context': ''}})
        reopened.update({'cue': 'en/cue_a'})
        self.assertEqual(reopened.settings['cues'], {})
        spec = quick_project.snapshot(reopened.cues['en/cue_a'], reopened.settings)
        self.assertIn('Wait for me.', spec['direction'])
        self.assertNotIn('urgent', spec['direction'])

    def test_character_card_is_shared_across_cues_and_languages(self):
        self.project.update({'cast': 'A', 'voice': 'voice_lena_test', 'personality': '说话克制。'})
        with patch('voicebench.providers.live', return_value=(WAV, {})) as generate:
            self.project.start(['en/cue_a', 'zh-CN/cue_a', 'en/cue_b'], 'test-key')
            self.wait_for_batch()
        self.assertEqual(generate.call_count, 3)
        for call in generate.call_args_list:
            spec = call.args[0]
            session = providers.live_start_event(spec)['session']
            same_character = spec['text'] != 'Wait for me.'
            voice = {'id': 'voice_lena_test'} if same_character else quick_project.DEFAULT_VOICE
            self.assertEqual(session['audio']['output']['voice'], voice)
            self.assertEqual('说话克制' in session['instructions'], same_character)
            self.assertNotIn('说话克制', json.dumps(session['input'], ensure_ascii=False))

    def test_existing_voices_are_kept_when_saving_character_card(self):
        self.project.settings_path.write_text(json.dumps({'voices': {'A': 'cedar', 'B': 'marin'}}), encoding='utf-8')
        reopened = quick_project.Project(self.root, self.default)
        reopened.update({'cast': 'A', 'personality': '慢条斯理。'})
        reopened.import_sheet(SHEET)
        saved = quick_project.Project(self.root, self.default)
        self.assertEqual(saved.settings['characters'], {
            'A': {'voice': 'cedar', 'personality': '慢条斯理。'}, 'B': {'voice': 'marin'},
        })

    def test_error_does_not_replace_saved_wav_or_retry(self):
        self.project.key = 'test-key'
        with patch('voicebench.providers.live', return_value=(WAV, {})):
            self.project.start(['en/cue_a'], '')
            self.wait_for_batch()
        with patch('voicebench.providers.live', side_effect=providers.Failure('音色无权使用')) as generate:
            self.project.start(['en/cue_a'], '')
            self.wait_for_batch()
        generate.assert_called_once()
        self.assertEqual(self.project.results()['jobs']['en/cue_a']['message'], '音色无权使用')
        self.assertEqual(self.project.audio_path('en/cue_a').read_bytes(), WAV)

    def test_stop_during_staging_preserves_the_existing_wav(self):
        cue_id = 'en/cue_a'
        with patch('voicebench.providers.live', return_value=(WAV, {})):
            self.project.start([cue_id], 'test-key')
            self.wait_for_batch()
        old_path = self.project.audio_path(cue_id)
        replacement = audio.encode(24000, 1, array.array('h', [500] * 200))
        stage_file = quick_project.stage_file

        @contextmanager
        def stop_before_replace(path, data):
            with stage_file(path, data) as temporary:
                self.project.stop_batch()
                yield temporary

        with (
            patch('voicebench.providers.live', return_value=(replacement, {})),
            patch('voicebench.quick_project.stage_file', side_effect=stop_before_replace),
        ):
            self.project.start([cue_id], '')
            self.wait_for_batch()
        self.assertEqual(old_path.read_bytes(), WAV)
        self.assertEqual(list(old_path.parent.iterdir()), [old_path])

    def test_main_joins_recording_before_releasing_data_lock(self):
        recording = Event()
        finish = Event()

        def record(_, __):
            recording.set()
            if not finish.wait(5):
                raise TimeoutError('Test did not release the recording.')
            return WAV, {}

        def interrupt():
            self.project.start(['en/cue_a'], 'test-key')
            self.assertTrue(recording.wait(5))
            raise KeyboardInterrupt

        arguments = ['voicebench.quick', '--data', str(self.root), '--no-open']
        with (
            patch('sys.argv', arguments),
            patch.object(quick, 'Project', return_value=self.project),
            patch.object(quick, 'BoundedServer') as make_server,
            patch('voicebench.providers.live', side_effect=record),
            ThreadPoolExecutor(max_workers=1) as pool,
        ):
            server = make_server.return_value.__enter__.return_value
            server.server_port = 8766
            server.serve_forever.side_effect = interrupt
            run = pool.submit(quick.main)
            try:
                self.assertTrue(self.project.stop.wait(5))
                self.assertFalse(run.done())
                with self.assertRaises(DataDirectoryBusyError):
                    acquire_data_lock(self.project.config)
            finally:
                finish.set()
            run.result(timeout=5)
        self.assertFalse(self.project.results()['active'])
        self.assertEqual(self.project.results()['files'], {})
        with acquire_data_lock(self.project.config):
            self.assertFalse(list(self.project.output.rglob('*.wav')))

    def wait_for_batch(self):
        with self.project.lock:
            batch = self.project.batch
        if batch:
            batch.join(timeout=5)
            self.assertFalse(batch.is_alive())
