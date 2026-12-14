"""Regression checks for the bundled planet wall repair."""
import unittest
import tempfile
from pathlib import Path
import numpy as np
from terrain import gen_planet_maps as G
from terrain import wall_guard as W


class WallChecks(unittest.TestCase):
    def cube(self, n=128):
        return {f: np.full((n, n), 0.5) for f in G.FACES}

    def test_flat_unchanged(self):
        cube = self.cube()
        fixed, _ = W.repair(cube, .2)
        for f in cube:
            np.testing.assert_array_equal(fixed[f], cube[f])

    def test_steps_wide_ridges_diagonals_and_seams(self):
        cube = self.cube()
        cube['front'][:, 64:] = .95
        cube['back'][30:32, :] = .95
        np.fill_diagonal(cube['up'], .05)
        cube['left'][:, 0] = .95
        before = W.audit(cube, .4, -.1, 70)
        self.assertGreater(before['bad_pixels'], 0)
        self.assertGreater(before['seam_bad_pixels'], 0)
        fixed, _ = W.repair(cube, .4, -.1, 70)
        quantized = {f: np.rint(a * 65535) / 65535 for f, a in fixed.items()}
        self.assertEqual(W.audit(quantized, .4, -.1, 70)['bad_pixels'], 0)
        self.assertEqual(fixed['down'][64, 64], .5)
        self.assertTrue(all(np.isfinite(a).all() for a in fixed.values()))

    def test_missing_and_nonfinite_faces_fail(self):
        cube = self.cube()
        del cube['up']
        with self.assertRaises(ValueError):
            W.audit(cube, .2)
        cube = self.cube()
        cube['front'][0, 0] = np.nan
        with self.assertRaises(ValueError):
            W.repair(cube, .2)

    def test_nonconvergence_fails(self):
        cube = self.cube()
        cube['front'][:, 64:] = 1
        with self.assertRaises(RuntimeError):
            W.repair(cube, .4, angle=60, max_passes=1)

    def test_invalid_parameters_fail(self):
        for span, minimum, angle in [(np.nan, 0, 80), (.2, np.inf, 80),
                                      (.2, 0, np.nan), (0, 0, 80), (.2, -1, 80)]:
            with self.assertRaises(ValueError):
                W.audit(self.cube(), span, minimum, angle)

    def test_fin_below_broad_cliff_limit(self):
        cube = self.cube()
        cube['front'][64, 64] += .14
        before = W.audit(cube, .4)
        self.assertEqual(before['bad_pixels'], 0)
        self.assertGreater(before['fin_pixels'], 0)
        fixed, _ = W.repair(cube, .4)
        self.assertEqual(W.audit(fixed, .4)['fin_pixels'], 0)

    def test_cubemap_spacing(self):
        n = 128
        d = G.face_dirs('front', n)
        arc = np.arctan2(np.linalg.norm(np.cross(d[:, :-1], d[:, 1:]), axis=-1),
                         (d[:, :-1] * d[:, 1:]).sum(axis=-1))
        measured = W.limits(n, .2, -.1, 80)[0][:, :-1]
        np.testing.assert_allclose(measured, arc * np.tan(np.radians(80)) * .9 / .2,
                                   rtol=1e-6)

    def test_plate_runner_up_continuity(self):
        eps = 1e-9
        scores = np.array([[1, .995 + eps, .995 - eps],
                           [1, .995 - eps, .995 + eps]])
        values = G.blend_plate_heights(scores, np.array([0., -1., 1.]))
        self.assertLess(abs(values[0] - values[1]), 1e-6)
        interior = G.blend_plate_heights(np.array([[1., .5, .4]]),
                                        np.array([.7, -1., 1.]))
        self.assertAlmostEqual(float(interior[0]), .7)
        junction = G.blend_plate_heights(np.ones((1, 3)), np.array([0., -1., 1.]))
        self.assertAlmostEqual(float(junction[0]), 0.)

    def test_generator_checks_final_export(self):
        from terrain import gen_mat
        def step(p, seed):
            return np.where(p[..., 0] > .1, 1., 0.)
        with tempfile.TemporaryDirectory() as tmp:
            G.generate('TestWorld', step, 1, 32, tmp, hill_span=.4, hill_min=-.1,
                       wall_angle=60)
            cube = {f: gen_mat.read_png16(str(Path(tmp) / 'TestWorld' / (f + '.png')))
                       .astype(np.float64) / 65535 for f in G.FACES}
            self.assertEqual(W.audit(cube, .4, -.1, 60)['bad_pixels'], 0)


if __name__ == '__main__':
    unittest.main()
