"""`build.py --check`: what has to be equal for it to pass. No JDK needed, the build is replaced."""

import contextlib
import hashlib
import io
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build  # noqa: E402

BUILT = b'what the source builds to'


class Check(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.saved = (build.JAR, build.SHA, build.EMBEDDED, build.build, build.find_javac, sys.argv)
        self.addCleanup(self.restore)

        build.JAR = os.path.join(folder.name, 'mcsl-agent.jar')
        build.SHA = build.JAR + '.sha256'
        build.EMBEDDED = os.path.join(folder.name, 'embedded.jar')
        build.build = lambda javac, out_jar: hashlib.sha256(BUILT).hexdigest()
        build.find_javac = lambda explicit: 'javac'
        sys.argv = ['build.py', '--check']
        self.write(build.JAR, BUILT)
        self.write(build.EMBEDDED, BUILT)
        self.write(build.SHA, (hashlib.sha256(BUILT).hexdigest() + '  mcsl-agent.jar\n').encode())

    def restore(self):
        build.JAR, build.SHA, build.EMBEDDED, build.build, build.find_javac, sys.argv = self.saved

    @staticmethod
    def write(path, data):
        with open(path, 'wb') as handle:
            handle.write(data)

    def check(self):
        with contextlib.redirect_stdout(io.StringIO()):
            build.main()

    def test_the_committed_jars_that_match_the_source_pass(self):
        self.check()

    def test_both_jars_replaced_together_do_not_pass(self):
        # They stay equal to each other, and the recorded hash still matches a clean build.
        self.write(build.JAR, b'something else')
        self.write(build.EMBEDDED, b'something else')
        self.assertRaises(SystemExit, self.check)

    def test_the_copy_inside_the_app_is_checked(self):
        self.write(build.EMBEDDED, b'something else')
        self.assertRaises(SystemExit, self.check)

    def test_a_recorded_hash_that_is_not_the_builds_does_not_pass(self):
        self.write(build.SHA, b'0' * 64 + b'  mcsl-agent.jar\n')
        self.assertRaises(SystemExit, self.check)


if __name__ == '__main__':
    unittest.main()
