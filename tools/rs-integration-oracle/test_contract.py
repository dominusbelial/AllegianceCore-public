import copy
import struct
import unittest

from contract import crc, normalize_packet, first_divergence, difference
from observe import STREAMS


def packet(fmid, body):
    value = struct.pack('<HH', len(body) + 4, fmid) + body
    return (value + struct.pack('<I', crc(value))).hex()


def transcript():
    return dict(ready=True, connections=[dict(packets=[packet(35, struct.pack('<IIi', 69001, 5, 1))])],
        rng=dict(total=dict.fromkeys(STREAMS, 0), draws=[]))


class ExactContract(unittest.TestCase):
    def test_extra_draw_caught_even_with_identical_packets(self):
        left = transcript(); right = copy.deepcopy(left)
        right['rng']['total']['mission'] = 1
        right['rng']['draws'].append(dict(stream='mission', operation=1, argumentA=0, argumentB=0, bits='0000000000000000'))
        self.assertEqual(first_divergence(left, right), dict(field='rng.total.mission', expected=0, actual=1))

    def test_typed_draw_mismatch_with_equal_counts(self):
        left = transcript(); left['rng']['total']['map'] = 1
        left['rng']['draws'] = [dict(stream='map', operation=1, argumentA=0, argumentB=0, bits='0000000000000001')]
        right = copy.deepcopy(left); right['rng']['draws'][0]['operation'] = 4
        self.assertEqual(first_divergence(left, right)['field'], 'rng.draws.map[0].operation')

    def test_count_must_account_for_every_record(self):
        left = transcript(); left['rng']['total']['mission'] = 1
        with self.assertRaisesRegex(ValueError, 'every draw'):
            first_divergence(left, copy.deepcopy(left))

    def test_unaccounted_draws_cannot_be_reported_as_a_valid_difference(self):
        left = transcript(); right = copy.deepcopy(left)
        right['rng']['total']['mission'] = 1
        with self.assertRaisesRegex(ValueError, 'every draw'):
            first_divergence(left, right)

    def test_crc_is_validated_before_clock_normalization(self):
        raw = bytearray.fromhex(transcript()['connections'][0]['packets'][0]); raw[8] ^= 1
        with self.assertRaisesRegex(ValueError, 'CRC'):
            normalize_packet(raw.hex())

    def test_only_server_clock_changes_are_normalized(self):
        before = packet(35, struct.pack('<IIi', 69001, 5, 1))
        clock = packet(35, struct.pack('<IIi', 69001, 900, 1))
        client = packet(35, struct.pack('<IIi', 69002, 5, 1))
        self.assertEqual(normalize_packet(before), normalize_packet(clock))
        self.assertNotEqual(normalize_packet(before), normalize_packet(client))

    def test_an_extra_identical_packet_is_not_shed(self):
        left = transcript(); right = copy.deepcopy(left)
        right['connections'][0]['packets'].append(right['connections'][0]['packets'][0])
        self.assertEqual(first_divergence(left, right)['field'], 'family.connections[0].packets[1]')

    def test_first_wire_byte_is_named(self):
        left = transcript(); right = copy.deepcopy(left)
        right['connections'][0]['packets'][0] = packet(35, struct.pack('<IIi', 69002, 5, 1))
        found = first_divergence(left, right)
        self.assertEqual((found['fmid'], found['messageByte']), (35, 4))

    def test_packet_order_is_observable(self):
        left = transcript(); left['connections'][0]['packets'].append(packet(3, b''))
        right = copy.deepcopy(left); right['connections'][0]['packets'].reverse()
        self.assertEqual(first_divergence(left, right)['field'], 'family.connections[0].packets[0]')


if __name__ == '__main__':
    unittest.main()
