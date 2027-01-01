/*
 * QUANTCONNECT.COM - Democratizing Finance, Empowering Individuals.
 * Lean Algorithmic Trading Engine v2.0. Copyright 2014 QuantConnect Corporation.
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
*/

using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using QuantConnect.Data.Market;
using QuantConnect.Orders;
using QuantConnect.Orders.Fills;
using QuantConnect.Tests.Common.Data;

namespace QuantConnect.Tests.Common.Orders.Fills
{
    public partial class EquityFillModelTests
    {
        private static readonly DateTime _marketIfTouchedTime = new DateTime(2015, 6, 5, 11, 0, 0);

        // a buy with its trigger at 95, and the prices: open, high, low, close. A sell gets them mirrored around 100. The spread is 0.2
        // not touched
        [TestCase(96, 97, 95.01, 96, null)]
        // touched exactly, and the price comes back
        [TestCase(96, 97, 95, 97, 95.2)]
        // falls through it
        [TestCase(96, 96, 90, 90, 95.2)]
        // already beyond it at the open
        [TestCase(93, 96, 92, 96, 93.2)]
        public void MarketIfTouchedFills(double open, double high, double low, double close, double? expectedPrice)
        {
            foreach (var isBuy in new[] { true, false })
            {
                foreach (var model in new FillModel[] { new EquityFillModel(), new FillModel() })
                {
                    decimal Mirror(double price) => isBuy ? (decimal)price : 200 - (decimal)price;
                    var bar = new TradeBar(_marketIfTouchedTime, Symbols.SPY, Mirror(open), Mirror(isBuy ? high : low), Mirror(isBuy ? low : high), Mirror(close), 100, Time.OneMinute);

                    var fill = MarketIfTouchedFill(model, isBuy, bar, _marketIfTouchedTime);

                    Assert.AreEqual(expectedPrice.HasValue ? OrderStatus.Filled : OrderStatus.Submitted, fill.Status);
                    Assert.AreEqual(expectedPrice.HasValue ? Mirror(expectedPrice.Value) : 0, fill.FillPrice);
                    Assert.AreEqual(expectedPrice.HasValue ? (isBuy ? 10 : -10) : 0, fill.FillQuantity);
                }
            }
        }

        [TestCase("11:00", "11:00", false, true)]
        // the bar was already under way
        [TestCase("11:00", "11:00:01", false, false)]
        [TestCase("11:00", "11:01", false, false)]
        // no trades
        [TestCase("11:00", "11:00", true, false)]
        [TestCase("08:00", "08:00", false, false)]
        // the bar ends at the open
        [TestCase("09:29", "08:00", false, false)]
        [TestCase("09:30", "08:00", false, true)]
        [TestCase("15:59", "11:00", false, true)]
        [TestCase("16:00", "11:00", false, false)]
        public void MarketIfTouchedNeedsATradeAfterTheOrderInRegularHours(string barTime, string orderTime, bool isFillForward, bool shouldFill)
        {
            DateTime Parse(string time) => _marketIfTouchedTime.Date + TimeSpan.Parse(time, CultureInfo.InvariantCulture);
            var bar = new TradeBar(Parse(barTime), Symbols.SPY, 94, 94, 94, 94, 100, Time.OneMinute);

            var fill = MarketIfTouchedFill(new EquityFillModel(), true, isFillForward ? (TradeBar)bar.Clone(true) : bar, Parse(orderTime));

            Assert.AreEqual(shouldFill ? OrderStatus.Filled : OrderStatus.Submitted, fill.Status);
        }

        [Test]
        public void MarketIfTouchedFillsAtTheFirstTickThatTouchesIt()
        {
            var time = _marketIfTouchedTime;
            var config = CreateTickConfig(Symbols.SPY);
            var equity = CreateEquity(config);
            var order = MarketIfTouchedOrder(true, time);
            Tick Trade(double seconds, decimal price) => new Tick(time.AddSeconds(seconds), Symbols.SPY, "", "P", 100, price);

            OrderEvent Fill(params Tick[] ticks)
            {
                TimeKeeper.SetUtcDateTime(ticks.Last().Time.ConvertToUtc(TimeZones.NewYork));
                equity.Update(ticks.ToList<QuantConnect.Data.BaseData>(), typeof(Tick));
                return new EquityFillModel().Fill(new FillModelParameters(equity, order, new MockSubscriptionDataConfigProvider(config), Time.OneHour, null, _ => { })).Single();
            }

            equity.SetMarketPrice(new Tick(time, Symbols.SPY, 94.9m, 95.1m));
            // the trade at the time of the order came before it
            Assert.AreEqual(OrderStatus.Submitted, Fill(Trade(0, 94)).Status);
            Assert.AreEqual(OrderStatus.Submitted, Fill(Trade(1, 95.01m)).Status);
            var fill = Fill(Trade(2, 95.3m), Trade(2, 94.8m), Trade(2, 94));
            Assert.AreEqual(OrderStatus.Filled, fill.Status);
            Assert.AreEqual(95m, fill.FillPrice);
        }

        private static StopMarketOrder MarketIfTouchedOrder(bool isBuy, DateTime time)
        {
            return new StopMarketOrder(Symbols.SPY, isBuy ? 10 : -10, isBuy ? 95 : 105, time.ConvertToUtc(TimeZones.NewYork),
                properties: new InteractiveBrokersOrderProperties { MarketIfTouched = true }) { Id = 7, Status = OrderStatus.Submitted };
        }

        private OrderEvent MarketIfTouchedFill(FillModel model, bool isBuy, TradeBar bar, DateTime orderTime)
        {
            var config = CreateTradeBarConfig(Symbols.SPY);
            var equity = CreateEquity(config);
            TimeKeeper.SetUtcDateTime(bar.EndTime.ConvertToUtc(TimeZones.NewYork));
            equity.SetMarketPrice(bar);
            equity.SetMarketPrice(new QuoteBar(bar.Time, Symbols.SPY, new Bar(99.9m, 99.9m, 99.9m, 99.9m), 1, new Bar(100.1m, 100.1m, 100.1m, 100.1m), 1, Time.OneMinute));

            return model.Fill(new FillModelParameters(equity, MarketIfTouchedOrder(isBuy, orderTime), new MockSubscriptionDataConfigProvider(config),
                Time.OneHour, null, _ => { })).Single();
        }
    }
}
