import importlib.machinery
import importlib.util
import pathlib
import unittest

loader = importlib.machinery.SourceFileLoader("podlab_noise", str(pathlib.Path(__file__).with_name("podlab-noise")))
spec = importlib.util.spec_from_loader(loader.name, loader)
m = importlib.util.module_from_spec(spec)
loader.exec_module(m)

class FakeSocket:
    def __init__(self, replies):
        self.replies = iter(replies)
        self.out = []
    def settimeout(self, _):
        pass
    def recv(self, _):
        value = next(self.replies, None)
        if value is None:
            raise TimeoutError
        return value
    def send(self, payload):
        self.out.append(payload)
        return len(payload)

class ProtocolTests(unittest.TestCase):
    def test_wire_modes(self):
        for name, value in {"off": 1, "anc": 2, "transparency": 3, "adaptive": 4}.items():
            self.assertEqual(m.frame(name).hex(), f"0400040009000d{value:02x}000000")

    def test_waits_for_handshake_and_exact_mode(self):
        desired = m.frame("anc")
        sock = FakeSocket([b"other", m.HELLO_ACK, None, m.frame("off"), desired])
        self.assertTrue(m.exchange(sock, "anc"))
        self.assertEqual(sock.out, [m.HELLO, m.SUBSCRIBE, desired])

    def test_missing_ack_not_confirmation(self):
        sock = FakeSocket([m.HELLO_ACK, None, m.frame("off"), None])
        self.assertFalse(m.exchange(sock, "anc"))

    def test_no_aap_handshake_no_command(self):
        sock = FakeSocket([None])
        with self.assertRaises(OSError):
            m.exchange(sock, "anc")
        self.assertEqual(sock.out, [m.HELLO])

    def test_invalid_argument_never_reaches_bluetooth(self):
        self.assertEqual(m.main(["00:11:22:33:44:55; false", "anc"]), 2)
        self.assertEqual(m.main(["00:11:22:33:44:55", "unknown"]), 2)

if __name__ == "__main__":
    unittest.main()
