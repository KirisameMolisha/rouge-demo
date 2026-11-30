using System;
using System.Collections.Generic;
using NUnit.Framework;
using Rouge.Battle.Blessing;
using Rouge.Battle.Run;
using Rouge.Core.Data;
using Rouge.Save;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rouge.Tests
{
    /// <summary>
    /// 赐福三选一的 EditMode 测试：池抽样、三档理智权重、全拒不拉黑、次数上限与邪神腐化。
    /// 使用真实资源 <c>Assets/ScriptableObjects/Blessings/BlessingPool.asset</c>，不依赖战斗场景。
    /// </summary>
    [TestFixture]
    public sealed class BlessingOfferEditModeTests
    {
        private const string PoolPath = "Assets/ScriptableObjects/Blessings/BlessingPool.asset";

        private readonly List<GameObject> _createdObjects = new List<GameObject>();
        private BlessingPoolSO _pool;

        [SetUp]
        public void SetUp()
        {
            _createdObjects.Clear();
            _pool = AssetDatabase.LoadAssetAtPath<BlessingPoolSO>(PoolPath);
            Assert.IsNotNull(_pool, "赐福池资源缺失：" + PoolPath);
            Assert.IsNull(_pool.ValidatePool(), _pool.ValidatePool());
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _createdObjects.Count; i++)
            {
                if (_createdObjects[i] != null)
                {
                    Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();
        }

        [Test]
        public void BlessingPool_SamplesDistinctEligibleOptions()
        {
            List<BlessingDefinitionSO> results = new List<BlessingDefinitionSO>();
            System.Random rng = new System.Random(20261130);
            string reason;
            Assert.IsTrue(_pool.TryBuildOffer(100f, new string[0], rng, results, out reason), reason);
            Assert.AreEqual(_pool.offerCount, results.Count, "三选一应抽出 3 张候选");

            HashSet<string> ids = new HashSet<string>();
            for (int i = 0; i < results.Count; i++)
            {
                BlessingDefinitionSO blessing = results[i];
                Assert.IsNotNull(blessing);
                Assert.IsTrue(ids.Add(blessing.Id), "同一次三选一不应出现重复赐福：" + blessing.Id);
                Assert.IsNotNull(_pool.GetById(blessing.Id), "抽出的赐福应属于赐福池：" + blessing.Id);
            }

            string firstId = _pool.entries[0].Id;
            string secondId = _pool.entries[1].Id;
            string[] excluded = new string[] { firstId, secondId };
            for (int round = 0; round < 30; round++)
            {
                results.Clear();
                Assert.IsTrue(_pool.TryBuildOffer(60f, excluded, new System.Random(round), results, out reason), reason);
                for (int i = 0; i < results.Count; i++)
                {
                    Assert.IsFalse(results[i].Id == firstId || results[i].Id == secondId, "已排除的赐福不应再次抽到：" + results[i].Id);
                }
            }
        }

        [Test]
        public void BlessingRarityWeights_RiseWithLowerSanity()
        {
            BlessingSanityBand high = _pool.ResolveSanityBand(100f);
            BlessingSanityBand mid = _pool.ResolveSanityBand(50f);
            BlessingSanityBand low = _pool.ResolveSanityBand(10f);

            Assert.Greater(high.GetWeight(BlessingRarity.Common), high.GetWeight(BlessingRarity.Rare), "高理智：中品质出率应低于低品质");
            Assert.Greater(high.GetWeight(BlessingRarity.Rare), high.GetWeight(BlessingRarity.Epic), "高理智：高品质出率应最低");

            Assert.Greater(mid.GetWeight(BlessingRarity.Epic), high.GetWeight(BlessingRarity.Epic), "中理智：高品质出率应提高");
            Assert.Greater(mid.GetWeight(BlessingRarity.Rare), high.GetWeight(BlessingRarity.Rare), "中理智：中品质出率应提高");
            Assert.Less(mid.GetWeight(BlessingRarity.Common), high.GetWeight(BlessingRarity.Common), "中理智：低品质出率应降低");

            Assert.Greater(low.GetWeight(BlessingRarity.Epic), mid.GetWeight(BlessingRarity.Epic), "低理智：高品质出率应继续提高");
            Assert.LessOrEqual(low.GetWeight(BlessingRarity.Rare), mid.GetWeight(BlessingRarity.Rare), "低理智：中品质出率不应再提高");
            Assert.Less(low.GetWeight(BlessingRarity.Common), mid.GetWeight(BlessingRarity.Common), "低理智：低品质出率应继续降低");

            int highCommon;
            int highEpic;
            int lowCommon;
            int lowEpic;
            CountRarities(100f, 800, out highCommon, out highEpic);
            CountRarities(10f, 800, out lowCommon, out lowEpic);

            Assert.Greater(lowEpic, highEpic * 2, "低理智抽到高品质的次数应显著高于高理智（低 " + lowEpic + " / 高 " + highEpic + "）");
            Assert.Greater(highCommon, lowCommon, "高理智抽到低品质的次数应显著高于低理智（高 " + highCommon + " / 低 " + lowCommon + "）");
        }

        [Test]
        public void RejectAll_DoesNotBlacklistAndDoesNotRefillImmediately()
        {
            FakeAxes axes = new FakeAxes();
            axes.SetSanity(100);
            BlessingRunState state = CreateState(axes, 12345);
            string reason;

            Assert.IsTrue(state.RequestOffer(1, out reason), reason);
            Assert.IsTrue(state.HasPendingOffer);
            List<string> rejectedIds = new List<string>();
            for (int i = 0; i < state.PendingOffer.Options.Length; i++)
            {
                rejectedIds.Add(state.PendingOffer.Options[i].Id);
            }

            int offerCountBefore = state.OfferCount;
            Assert.IsTrue(state.RejectAll(), "有待处理三选一时应能全部拒绝");
            Assert.IsFalse(state.HasPendingOffer, "全部拒绝后不应继续挂起弹窗");
            Assert.AreEqual(offerCountBefore, state.OfferCount, "全部拒绝本身不应立即补发新三选一");
            Assert.AreEqual(0, state.Accepted.Count, "全部拒绝不应接受任何赐福");

            Assert.IsTrue(state.RequestOffer(2, out reason), "下一个区域仍应能正常弹出三选一：" + reason);
            HashSet<string> overlap = new HashSet<string>();
            for (int i = 0; i < state.PendingOffer.Options.Length; i++)
            {
                if (rejectedIds.Contains(state.PendingOffer.Options[i].Id))
                {
                    overlap.Add(state.PendingOffer.Options[i].Id);
                }
            }

            Assert.Greater(overlap.Count, 0, "刚被全部拒绝的赐福仍在池内，应能被后续区域再次抽到");

            int seedsWithOverlap = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                FakeAxes loopAxes = new FakeAxes();
                loopAxes.SetSanity(10);
                BlessingRunState loopState = CreateState(loopAxes, seed);
                Assert.IsTrue(loopState.RequestOffer(1, out reason), reason);
                HashSet<string> rejected = new HashSet<string>();
                for (int i = 0; i < loopState.PendingOffer.Options.Length; i++)
                {
                    rejected.Add(loopState.PendingOffer.Options[i].Id);
                }

                Assert.IsTrue(loopState.RejectAll());
                bool found = false;
                while (loopState.RequestOffer(2, out reason))
                {
                    for (int i = 0; i < loopState.PendingOffer.Options.Length; i++)
                    {
                        if (rejected.Contains(loopState.PendingOffer.Options[i].Id))
                        {
                            found = true;
                        }
                    }

                    Assert.IsTrue(loopState.Accept(0), "后续三选一应能正常接受");
                }

                if (found)
                {
                    seedsWithOverlap++;
                }
            }

            Assert.Greater(seedsWithOverlap, 30, "大量种子下应能反复抽到曾被全部拒绝的赐福，证明它们未被拉黑");
        }

        [Test]
        public void OfferCap_StopsAfterThreeAndEvilBlessingAddsCorruption()
        {
            FakeAxes axes = new FakeAxes();
            axes.SetSanity(10);
            BlessingRunState state = CreateState(axes, 7);
            string reason;

            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(state.RequestOffer(i + 1, out reason), reason);
                Assert.IsTrue(state.RejectAll());
            }

            Assert.AreEqual(3, state.OfferCount);
            Assert.IsTrue(state.IsExhausted);
            Assert.IsFalse(state.RequestOffer(4, out reason), "超过每局上限后不应再弹出三选一");
            Assert.IsNotNull(reason);
            StringAssert.Contains("上限", reason);

            bool foundEvil = false;
            for (int seed = 0; seed < 200 && !foundEvil; seed++)
            {
                FakeAxes evilAxes = new FakeAxes();
                evilAxes.SetSanity(10);
                BlessingRunState evilState = CreateState(evilAxes, seed);
                if (!evilState.RequestOffer(1, out reason))
                {
                    continue;
                }

                for (int i = 0; i < evilState.PendingOffer.Options.Length; i++)
                {
                    BlessingDefinitionSO blessing = evilState.PendingOffer.Options[i];
                    if (blessing == null || !blessing.IsEvilPantheon)
                    {
                        continue;
                    }

                    int corruptionBefore = evilAxes.Corruption;
                    int gain = blessing.CorruptionGain;
                    Assert.IsTrue(evilState.Accept(i), "邪神赐福应能正常接受");
                    Assert.AreEqual(corruptionBefore + gain, evilAxes.Corruption, "邪神赐福应按 SO 数值增加腐化");
                    Assert.AreEqual(1, evilState.Accepted.Count);
                    foundEvil = true;
                    break;
                }
            }

            Assert.IsTrue(foundEvil, "固定种子范围内应至少抽到一次邪神赐福");
        }

        private BlessingRunState CreateState(FakeAxes axes, int seed)
        {
            GameObject gameObject = new GameObject("BlessingStateTest");
            _createdObjects.Add(gameObject);
            BlessingRunState state = gameObject.AddComponent<BlessingRunState>();
            state.Configure(_pool, axes);
            state.SetRandomSeed(seed);
            return state;
        }

        private void CountRarities(float sanity, int samples, out int common, out int epic)
        {
            common = 0;
            epic = 0;
            List<BlessingDefinitionSO> results = new List<BlessingDefinitionSO>();
            string reason;
            for (int i = 0; i < samples; i++)
            {
                Assert.IsTrue(_pool.TryBuildOffer(sanity, new string[0], new System.Random(i), results, out reason), reason);
                for (int j = 0; j < results.Count; j++)
                {
                    if (results[j].Rarity == BlessingRarity.Common)
                    {
                        common++;
                    }
                    else if (results[j].Rarity == BlessingRarity.Epic)
                    {
                        epic++;
                    }
                }
            }
        }

        private sealed class FakeAxes : IRunAxesService
        {
            private int _corruption;
            private int _sanity = 100;
            private int _gainedExp;
            private int _permanentCorruptionFloor;

            public int Corruption
            {
                get { return _corruption; }
            }

            public int Sanity
            {
                get { return _sanity; }
            }

            public int GainedExp
            {
                get { return _gainedExp; }
            }

            public int PermanentCorruptionFloor
            {
                get { return _permanentCorruptionFloor; }
            }

            public event Action<int, int> AxesChanged
            {
                add { }
                remove { }
            }

            public event Action CorruptionReachedFull
            {
                add { }
                remove { }
            }

            public event Action SanityReachedZero
            {
                add { }
                remove { }
            }

            public void SetSanity(int sanity)
            {
                _sanity = Mathf.Clamp(sanity, 0, 100);
            }

            public void InitializeFromMercenary(SaveMercenary mercenary)
            {
            }

            public void AddCorruption(int amount)
            {
                _corruption = Mathf.Clamp(_corruption + amount, _permanentCorruptionFloor, 100);
            }

            public void AddSanity(int amount)
            {
                _sanity = Mathf.Clamp(_sanity + amount, 0, 100);
            }

            public void AddExperience(int amount)
            {
                _gainedExp += amount;
            }
        }
    }
}
