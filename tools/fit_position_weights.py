#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Fits the computer player's position weights (src/Arcanum.Bots/Positions/position-weights.json).

usage: fit_position_weights.py <positions.csv> <start-weights.json> <out.json> [lambda] [--multiplayer]

The positions come from tests/Arcanum.Data.Tests/EvaluatorTrainingData.cs (ARCANUM_TRAIN=all, ARCANUM_TRAIN_OUT=file):
one line per position, player 0's features minus player 1's, and whether player 0 won. This fits a logistic regression
of the result on the differences (the evaluator's sigmoid of the strength difference over Scale), with an L2 pull toward
the start weights. Each weight keeps its sign (a strength never counts against its owner, a danger never for it); a
feature present in fewer than 100 positions keeps its start value. A fifth of the games is held out and both the start
and the fitted weights are scored on it.

--multiplayer: positions from games of more than two players (WritesCommanderPositionsWhenProvided: each player against
the strongest opponent). A player wins less than half of these even when level, so the fit adds a free intercept for
that and doesn't mirror the positions; the intercept isn't a weight and isn't written.
"""
import json
import sys

import numpy as np

POSITIVE = set("Life Card Mana CreatureBase Power Toughness EvasivePower Deathtouch FirstStrike DoubleStrike Lifelink "
               "Trample Vigilance Protected Ability Engine OtherPermanent Planeswalker Loyalty Synergy Pressure".split())
NEGATIVE = set("LethalDanger Poison ShortLibrary CantAttack".split())


def main():
    multiplayer = '--multiplayer' in sys.argv
    args = [a for a in sys.argv[1:] if a != '--multiplayer']
    path, weights_path, out = args[0], args[1], args[2]
    lam = float(args[3]) if len(args) > 3 else 1.0
    names = open(path).readline().strip().split(',')[3:]
    data = np.loadtxt(path, delimiter=',', skiprows=1)
    game, y, X = data[:, 0], data[:, 2], data[:, 3:]
    w0 = json.load(open(weights_path))
    scale = w0['Scale']
    prior = np.array([w0[n] for n in names]) / scale

    rng = np.random.default_rng(1)
    games = np.unique(game)
    rng.shuffle(games)
    test = np.isin(game, games[:len(games) // 5])

    def both_seats(X, y):
        if multiplayer:
            return np.hstack([X, np.ones((len(X), 1))]), y
        return np.vstack([X, -X]), np.concatenate([y, 1 - y])

    Xtr, ytr = both_seats(X[~test], y[~test])
    Xte, yte = both_seats(X[test], y[test])

    def loss(c, X, y):
        p = 1 / (1 + np.exp(-np.clip(X @ c, -30, 30)))
        return -np.mean(y * np.log(p + 1e-12) + (1 - y) * np.log(1 - p + 1e-12))

    def accuracy(c, X, y):
        return np.mean(((X @ c) > 0) == (y > 0.5))

    lo = np.array([0 if m in POSITIVE else -np.inf for m in names])
    hi = np.array([0 if m in NEGATIVE else np.inf for m in names])
    rare = (X != 0).sum(0) < 100
    lo[rare] = hi[rare] = prior[rare]
    if multiplayer:  # the intercept: free, pulled toward 0
        prior, lo, hi = np.append(prior, 0.0), np.append(lo, -np.inf), np.append(hi, np.inf)
    c = np.clip(prior.copy(), lo, hi)
    n = len(ytr)
    fixed = lo == hi
    for _ in range(30):  # active set: Newton on the free weights; a weight that crosses its sign is held at 0
        free = ~fixed
        for _ in range(200):
            p = 1 / (1 + np.exp(-np.clip(Xtr @ c, -30, 30)))
            g = Xtr.T @ (p - ytr) / n + lam / n * (c - prior)
            H = (Xtr * (p * (1 - p))[:, None]).T @ Xtr / n + lam / n * np.eye(len(c))
            step = np.zeros(len(c))
            step[free] = np.linalg.solve(H[np.ix_(free, free)], g[free])
            # Damped: halve the step while it makes the (regularized) training loss worse.
            def objective(c):
                return loss(c, Xtr, ytr) + lam / (2 * n) * np.sum((c - prior) ** 2)
            before = objective(c)
            while objective(c - step) > before and np.abs(step).max() > 1e-9:
                step /= 2
            c -= step
            if np.abs(step).max() < 1e-7:
                break
        bad = (c < lo - 1e-9) | (c > hi + 1e-9)
        if not bad.any():
            break
        c = np.where(bad, np.where(c < lo, lo, hi), c)
        fixed |= bad

    print(f"positions: train {len(ytr)}, test {len(yte)}")
    print(f"start  test loss {loss(prior, Xte, yte):.4f} accuracy {accuracy(prior, Xte, yte):.3f}")
    print(f"fitted test loss {loss(c, Xte, yte):.4f} accuracy {accuracy(c, Xte, yte):.3f}")
    if multiplayer:
        print(f"  intercept {c[-1] * scale:7.2f}")
    for name, a, b, k in zip(names, prior * scale, c * scale, (X != 0).sum(0)):
        print(f"  {name:24s} {a:7.2f} -> {b:7.2f}   (in {k} positions)")
    w = dict(w0)
    for name, v in zip(names, c * scale):
        w[name] = round(float(v), 2) + 0.0
    with open(out, 'w') as f:
        json.dump(w, f, indent=2)
        f.write('\n')


if __name__ == '__main__':
    main()
