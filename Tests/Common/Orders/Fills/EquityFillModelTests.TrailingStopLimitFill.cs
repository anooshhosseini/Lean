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
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using QuantConnect.Data;
using QuantConnect.Data.Market;
using QuantConnect.Orders;
using QuantConnect.Orders.Fills;
using QuantConnect.Tests.Common.Data;

namespace QuantConnect.Tests.Common.Orders.Fills
{
    public partial class EquityFillModelTests
    {
        private static readonly DateTime _trailingStopLimitTime = new DateTime(2015, 6, 5, 11, 0, 0);

        // the stop starts at 95 and trails by 5, the limit is 0.5 further. Prices for a sell, a buy gets them mirrored around 100:
        // the bars are open, high, low, close
        [Test]
        public void TrailingStopLimitTrailsAndFillsInTheBarThatTriggersIt([Values] bool isSell, [Values] bool isEquityModel)
        {
            var (order, fill, updates) = TrailingStopLimitSetup(isSell, isEquityModel, 0.5m);

            Assert.AreEqual(OrderStatus.Submitted, fill(100, 102, 96, 101).Status);
            // the low of the same bar can be from before the stop moved above it
            Assert.AreEqual(Mirror(isSell, 97), order.StopPrice);
            // it doesn't move back
            Assert.AreEqual(OrderStatus.Submitted, fill(101, 101, 98, 99).Status);
            Assert.AreEqual(Mirror(isSell, 97), order.StopPrice);
            Assert.IsFalse(order.StopTriggered);

            // the close is better than the limit of 96.5. The low could be from right after the stop: the worst case, but not worse than the limit
            var result = fill(99, 99, 96.8m, 98);
            Assert.AreEqual(OrderStatus.Filled, result.Status);
            Assert.AreEqual(Mirror(isSell, 96.8m), result.FillPrice);
            Assert.AreEqual(order.Quantity, result.FillQuantity);
            Assert.AreEqual(OrderType.TrailingStop, result.OrderType);
            Assert.IsTrue(order.StopTriggered);
            Assert.AreEqual(2, updates.Count);
        }

        [Test]
        public void TrailingStopLimitDoesNotFillWorseThanItsLimit([Values] bool isSell, [Values] bool isEquityModel)
        {
            var (order, fill, updates) = TrailingStopLimitSetup(isSell, isEquityModel, 0.5m);

            // it falls through the stop at 95 and the limit at 94.5, where a trailing stop order fills
            Assert.AreEqual(OrderStatus.Submitted, fill(96, 96, 90, 91).Status);
            Assert.IsTrue(order.StopTriggered);
            Assert.AreEqual(_trailingStopLimitTime.AddMinutes(1).ConvertToUtc(TimeZones.NewYork), order.StopTriggeredTime);
            Assert.AreEqual(1, updates.Count);

            Assert.AreEqual(OrderStatus.Submitted, fill(91, 94.4m, 90, 92).Status);
            // it's a limit order now, the stop doesn't trail anymore
            Assert.AreEqual(Mirror(isSell, 95), order.StopPrice);

            // back through the limit
            var result = fill(92, 99, 92, 98);
            Assert.AreEqual(OrderStatus.Filled, result.Status);
            Assert.AreEqual(Mirror(isSell, 94.5m), result.FillPrice);
            Assert.AreEqual(order.Quantity, result.FillQuantity);
            Assert.AreEqual(Mirror(isSell, 95), order.StopPrice);
            Assert.AreEqual(1, updates.Count);
        }

        [Test]
        public void TrailingStopLimitTriggersWithTheTrailingStop([Values] bool isSell)
        {
            // the stop is reached exactly
            foreach (var limitOffset in new decimal?[] { null, 0, 50 })
            {
                var (order, fill, _) = TrailingStopLimitSetup(isSell, true, limitOffset);
                Assert.AreEqual(OrderStatus.Submitted, fill(100, 100, 95.01m, 96).Status);
                var result = fill(96, 96, 95, 95.5m);

                Assert.AreEqual(OrderStatus.Filled, result.Status);
                Assert.AreEqual(Mirror(isSell, 95), result.FillPrice);
                Assert.AreEqual(limitOffset.HasValue, order.StopTriggered);
            }
        }

        [TestCase("08:00", false)]
        // the bar ends at the open
        [TestCase("09:29", false)]
        [TestCase("09:30", true)]
        [TestCase("11:00", true)]
        [TestCase("16:30", false)]
        public void TrailingStopLimitOnlyWorksInRegularHours(string timeOfDay, bool shouldTrigger)
        {
            var (order, fill, _) = TrailingStopLimitSetup(true, true, 0.5m, new DateTime(2015, 6, 5) + TimeSpan.Parse(timeOfDay, CultureInfo.InvariantCulture));

            Assert.AreEqual(shouldTrigger ? OrderStatus.Filled : OrderStatus.Submitted, fill(96, 96, 94.8m, 95).Status);
            Assert.AreEqual(shouldTrigger, order.StopTriggered);
        }

        private static decimal Mirror(bool isSell, decimal price) => isSell ? price : 200 - price;

        /// <returns>The order, a function that sends the next minute bar and returns what happens to the order, and the updates of the order</returns>
        private (TrailingStopOrder Order, Func<decimal, decimal, decimal, decimal, OrderEvent> Fill, List<Order> Updates) TrailingStopLimitSetup(bool isSell,
            bool isEquityModel, decimal? limitOffset, DateTime? startTime = null)
        {
            var time = startTime ?? _trailingStopLimitTime;
            var config = CreateTradeBarConfig(Symbols.SPY);
            var configProvider = new MockSubscriptionDataConfigProvider(config);
            var equity = CreateEquity(config);
            var model = isEquityModel ? new EquityFillModel() : new FillModel();
            var updates = new List<Order>();
            var order = new TrailingStopOrder(Symbols.SPY, isSell ? -10 : 10, isSell ? 95 : 105, 5, false, time.ConvertToUtc(TimeZones.NewYork),
                properties: new InteractiveBrokersOrderProperties { TrailingStopLimitOffset = limitOffset }) { Id = 7, Status = OrderStatus.Submitted };

            return (order, (open, high, low, close) =>
            {
                var bar = isSell
                    ? new TradeBar(time, Symbols.SPY, open, high, low, close, 100, Time.OneMinute)
                    : new TradeBar(time, Symbols.SPY, 200 - open, 200 - low, 200 - high, 200 - close, 100, Time.OneMinute);
                time = time.AddMinutes(1);
                TimeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));
                equity.SetMarketPrice(bar);
                OrderEvent Fill() => model.Fill(new FillModelParameters(equity, order, configProvider, Time.OneHour, null, updates.Add)).Single();
                var result = Fill();
                if (result.Status != OrderStatus.Filled)
                {
                    // the engine checks the open orders before and after the algorithm gets the bar
                    Assert.AreEqual(OrderStatus.Submitted, Fill().Status);
                }
                return result;
            }, updates);
        }
    }
}
