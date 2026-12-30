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
using QuantConnect.Indicators;
using QuantConnect.Orders;
using QuantConnect.Orders.Fills;
using QuantConnect.Orders.Slippage;
using QuantConnect.Securities;
using QuantConnect.Securities.Equity;
using QuantConnect.Tests.Common.Data;

namespace QuantConnect.Tests.Common.Orders.Fills
{
    [TestFixture]
    public partial class EquityFillModelTests
    {
        // the market opens at 100 and then trades from 90 to 110: only the open counts
        [TestCase(10, 101, 0, OrderStatus.Filled, 100)]
        [TestCase(10, 100, 0, OrderStatus.Canceled, 0)]
        [TestCase(10, 99, 0, OrderStatus.Canceled, 0)]
        [TestCase(-10, 99, 0, OrderStatus.Filled, 100)]
        [TestCase(-10, 100, 0, OrderStatus.Canceled, 0)]
        [TestCase(-10, 101, 0, OrderStatus.Canceled, 0)]
        // 2% slippage
        [TestCase(10, 103, 0.02, OrderStatus.Filled, 102)]
        [TestCase(10, 101, 0.02, OrderStatus.Canceled, 0)]
        [TestCase(-10, 97, 0.02, OrderStatus.Filled, 98)]
        [TestCase(-10, 99, 0.02, OrderStatus.Canceled, 0)]
        public void LimitOnOpenOrderOnlyFillsAtTheOpen(int quantity, decimal limitPrice, decimal slippage, OrderStatus expectedStatus, decimal expectedPrice)
        {
            foreach (var (model, resolution) in new (FillModel, Resolution)[] {
                (new EquityFillModel(), Resolution.Minute), (new EquityFillModel(), Resolution.Daily), (new ImmediateFillModel(), Resolution.Minute) })
            {
                var config = CreateTradeBarConfig(Symbols.SPY, resolution);
                var equity = CreateEquity(config);
                equity.SetSlippageModel(new ConstantSlippageModel(slippage));
                var configProvider = new MockSubscriptionDataConfigProvider(config);

                var open = new DateTime(2015, 6, 5, 9, 30, 0);
                var order = new LimitOrder(Symbols.SPY, quantity, limitPrice, open.AddHours(-1).ConvertToUtc(TimeZones.NewYork), "",
                    new OrderProperties { TimeInForce = TimeInForce.OnOpen }) { Id = 7, Status = OrderStatus.Submitted };

                OrderEvent Fill(DateTime barTime, TimeSpan period)
                {
                    TimeKeeper.SetUtcDateTime((barTime + period).ConvertToUtc(TimeZones.NewYork));
                    equity.SetMarketPrice(new TradeBar(barTime, Symbols.SPY, 100, 110, 90, 105, 100, period));
                    return model.Fill(new FillModelParameters(equity, order, configProvider, Time.OneHour, null)).Single();
                }

                if (resolution == Resolution.Minute)
                {
                    // trades through the limit before the open don't count
                    var waiting = Fill(open.AddMinutes(-5), Time.OneMinute);
                    Assert.AreEqual(OrderStatus.Submitted, waiting.Status);
                    Assert.AreEqual(0, waiting.FillQuantity);
                }

                var fill = resolution == Resolution.Minute ? Fill(open, Time.OneMinute) : Fill(open, TimeSpan.FromHours(6.5) - Time.OneSecond);

                Assert.AreEqual(expectedStatus, fill.Status, $"{model.GetType().Name} {resolution}");
                Assert.AreEqual(expectedPrice, fill.FillPrice);
                Assert.AreEqual(expectedStatus == OrderStatus.Filled ? quantity : 0, fill.FillQuantity);
                Assert.AreEqual(order.Id, fill.OrderId);
                Assert.AreEqual(OrderType.Limit, fill.OrderType);
            }
        }

        // the market trades from 90 to 110 all day and closes at 100: only the close counts
        [TestCase(10, 101, 0, OrderStatus.Filled, 100)]
        [TestCase(10, 100, 0, OrderStatus.Canceled, 0)]
        [TestCase(10, 99, 0, OrderStatus.Canceled, 0)]
        [TestCase(-10, 99, 0, OrderStatus.Filled, 100)]
        [TestCase(-10, 100, 0, OrderStatus.Canceled, 0)]
        [TestCase(-10, 101, 0, OrderStatus.Canceled, 0)]
        // 2% slippage
        [TestCase(10, 103, 0.02, OrderStatus.Filled, 102)]
        [TestCase(10, 101, 0.02, OrderStatus.Canceled, 0)]
        [TestCase(-10, 97, 0.02, OrderStatus.Filled, 98)]
        [TestCase(-10, 99, 0.02, OrderStatus.Canceled, 0)]
        public void LimitOnCloseOrderOnlyFillsAtTheClose(int quantity, decimal limitPrice, decimal slippage, OrderStatus expectedStatus, decimal expectedPrice)
        {
            foreach (var (model, resolution) in new (FillModel, Resolution)[] {
                (new EquityFillModel(), Resolution.Minute), (new EquityFillModel(), Resolution.Daily), (new ImmediateFillModel(), Resolution.Minute) })
            {
                var config = CreateTradeBarConfig(Symbols.SPY, resolution);
                var equity = CreateEquity(config);
                equity.SetSlippageModel(new ConstantSlippageModel(slippage));
                var configProvider = new MockSubscriptionDataConfigProvider(config);

                var open = new DateTime(2015, 6, 5, 9, 30, 0);
                var close = new DateTime(2015, 6, 5, 16, 0, 0);
                var order = new LimitOrder(Symbols.SPY, quantity, limitPrice, open.AddHours(-1).ConvertToUtc(TimeZones.NewYork), "",
                    new OrderProperties { TimeInForce = TimeInForce.OnClose }) { Id = 7, Status = OrderStatus.Submitted };

                OrderEvent Fill(DateTime barTime, TimeSpan period, decimal closePrice)
                {
                    TimeKeeper.SetUtcDateTime((barTime + period).ConvertToUtc(TimeZones.NewYork));
                    equity.SetMarketPrice(new TradeBar(barTime, Symbols.SPY, 105, 110, 90, closePrice, 100, period));
                    return model.Fill(new FillModelParameters(equity, order, configProvider, Time.OneHour, null)).Single();
                }

                if (resolution == Resolution.Minute)
                {
                    // trades through the limit before the close don't count, neither at the open nor in the last minutes
                    foreach (var time in new[] { open.AddMinutes(-5), open, close.AddMinutes(-2) })
                    {
                        foreach (var price in new[] { 90, 110 })
                        {
                            var waiting = Fill(time, Time.OneMinute, price);
                            Assert.AreEqual(OrderStatus.Submitted, waiting.Status);
                            Assert.AreEqual(0, waiting.FillQuantity);
                        }
                    }
                }

                var fill = resolution == Resolution.Minute ? Fill(close.AddMinutes(-1), Time.OneMinute, 100) : Fill(open, close - open, 100);

                Assert.AreEqual(expectedStatus, fill.Status, $"{model.GetType().Name} {resolution}");
                Assert.AreEqual(expectedPrice, fill.FillPrice);
                Assert.AreEqual(expectedStatus == OrderStatus.Filled ? quantity : 0, fill.FillQuantity);
                Assert.AreEqual(order.Id, fill.OrderId);
                Assert.AreEqual(OrderType.Limit, fill.OrderType);
                if (expectedStatus == OrderStatus.Canceled)
                {
                    StringAssert.StartsWith("The limit on close order was canceled", fill.Message);
                }
            }
        }

        // the order is sent on Thursday, held until its parent fills on Friday at 11:00, and then works until the next auction
        [TestCase(true, "2015-06-05 15:59")]
        [TestCase(false, "2015-06-08 09:30")]
        public void TriggeredAuctionOrdersWaitForTheAuctionAfterTheTrigger(bool onClose, string auctionBar)
        {
            var config = CreateTradeBarConfig(Symbols.SPY, Resolution.Minute);
            var equity = CreateEquity(config);
            var configProvider = new MockSubscriptionDataConfigProvider(config);
            var triggered = new DateTime(2015, 6, 5, 11, 0, 0).ConvertToUtc(TimeZones.NewYork);
            var order = new LimitOrder(Symbols.SPY, 10, 1000, triggered.AddDays(-1), "",
                new OrderProperties { TimeInForce = onClose ? TimeInForce.OnClose : TimeInForce.OnOpen })
            {
                Id = 7,
                Status = OrderStatus.Submitted,
                Contingency = new OrderContingency(1, 1, [new(1, ContingencyType.OneTriggersOther, ContingencyRole.Child, true, triggered)])
            };

            OrderEvent Fill(DateTime barTime)
            {
                TimeKeeper.SetUtcDateTime(barTime.AddMinutes(1).ConvertToUtc(TimeZones.NewYork));
                equity.SetMarketPrice(new TradeBar(barTime, Symbols.SPY, 100, 110, 90, 105, 100, Time.OneMinute));
                return new EquityFillModel().Fill(new FillModelParameters(equity, order, configProvider, Time.OneHour, null)).Single();
            }

            Assert.AreEqual(OrderStatus.Submitted, Fill(new DateTime(2015, 6, 5, 11, 1, 0)).Status);
            Assert.AreEqual(OrderStatus.Submitted, Fill(new DateTime(2015, 6, 5, 15, 58, 0)).Status);

            var fill = Fill(Parse.DateTime(auctionBar));
            Assert.AreEqual(OrderStatus.Filled, fill.Status);
            Assert.AreEqual(onClose ? 105 : 100, fill.FillPrice);
        }

        // the bar opens with a bid of 99.9 and an ask of 100.1, and its trades go from low to high
        [TestCase(10, 105, 99.95, 101, 100, true)]
        [TestCase(10, 105, 100, 101, 0, true)]
        [TestCase(10, 105, 100.05, 101, 0, true)]
        [TestCase(-10, 95, 99, 100.05, 100, true)]
        [TestCase(-10, 95, 99, 100, 0, true)]
        [TestCase(-10, 95, 99, 99.95, 0, true)]
        // the limit price is the cap
        [TestCase(10, 99.8, 99.7, 101, 99.8, true)]
        [TestCase(10, 99.8, 99.85, 101, 0, true)]
        [TestCase(-10, 100.2, 99, 100.3, 100.2, true)]
        [TestCase(-10, 100.2, 99, 100.15, 0, true)]
        // the first trade is at 100.02: that's where the order rests if there are no quotes
        [TestCase(10, 105, 100.01, 101, 100.02, false)]
        [TestCase(10, 105, 100.02, 101, 0, false)]
        [TestCase(-10, 95, 99, 100.03, 100.02, false)]
        public void MidPriceOrderFillsAtTheMidpoint(int quantity, decimal limitPrice, decimal low, decimal high, decimal expectedPrice, bool quotes)
        {
            foreach (var model in new FillModel[] { new EquityFillModel(), new ImmediateFillModel() })
            {
                var (equity, fill) = MidPriceSetup(model, quantity, limitPrice, new DateTime(2015, 6, 5, 11, 0, 0));

                var result = fill(new DateTime(2015, 6, 5, 11, 0, 0), low, high, quotes ? 99.9m : 0);

                Assert.AreEqual(expectedPrice == 0 ? OrderStatus.Submitted : OrderStatus.Filled, result.Status, model.GetType().Name);
                Assert.AreEqual(expectedPrice, result.FillPrice);
                Assert.AreEqual(expectedPrice == 0 ? 0 : quantity, result.FillQuantity);
                Assert.AreEqual(OrderType.Limit, result.OrderType);
            }
        }

        // the order is sent at 11:00:30, so it can't take part in the bar under way, or is there before the market opens
        [TestCase("11:00:30", "11:00", false)]
        [TestCase("11:00:30", "11:01", true)]
        [TestCase("08:00", "09:29", false)]
        [TestCase("08:00", "09:30", true)]
        [TestCase("11:00", "15:59", true)]
        [TestCase("11:00", "16:00", false)]
        public void MidPriceOrderOnlyWorksInRegularHoursAfterItIsSent(string orderTime, string barTime, bool shouldFill)
        {
            var date = new DateTime(2015, 6, 5);
            var (_, fill) = MidPriceSetup(new EquityFillModel(), 10, 105, date + TimeSpan.Parse(orderTime, CultureInfo.InvariantCulture));

            Assert.AreEqual(shouldFill ? OrderStatus.Filled : OrderStatus.Submitted, fill(date + TimeSpan.Parse(barTime, CultureInfo.InvariantCulture), 99, 101, 99.9m).Status);
        }

        [Test]
        public void MidPriceOrderFollowsTheMidpoint()
        {
            var start = new DateTime(2015, 6, 5, 11, 0, 0);
            var (_, fill) = MidPriceSetup(new EquityFillModel(), 10, 105, start);

            // the market runs away from the order, and comes back a little: to the midpoint of 102, not to the one of 100 the order started with
            Assert.AreEqual(OrderStatus.Submitted, fill(start, 100.01m, 101, 99.9m).Status);
            Assert.AreEqual(OrderStatus.Submitted, fill(start.AddMinutes(1), 101.01m, 102, 100.9m).Status);
            var result = fill(start.AddMinutes(2), 101.99m, 102.5m, 101.9m);
            Assert.AreEqual(OrderStatus.Filled, result.Status);
            Assert.AreEqual(102, result.FillPrice);
        }

        [Test]
        public void MidPriceOrderUpdateDoesNotFillOnAnOldBar()
        {
            var start = new DateTime(2015, 6, 5, 11, 0, 0);
            var order = CreateMidPriceOrder(10, 99, start);
            var (equity, fill) = MidPriceSetup(new EquityFillModel(), order);

            // the trades went through the midpoint, but not through the cap
            Assert.AreEqual(OrderStatus.Submitted, fill(start, 99.5m, 101, 99.9m).Status);

            // the cap is raised above them two minutes later, without any new trade
            var updateTime = start.AddMinutes(3).ConvertToUtc(TimeZones.NewYork);
            TimeKeeper.SetUtcDateTime(updateTime);
            order.ApplyUpdateOrderRequest(new UpdateOrderRequest(updateTime, order.Id, new UpdateOrderFields { LimitPrice = 105 }));
            order.LastUpdateTime = updateTime;
            var config = CreateTradeBarConfig(Symbols.SPY);
            var stale = new EquityFillModel().Fill(new FillModelParameters(equity, order, new MockSubscriptionDataConfigProvider(config), Time.OneHour, null)).Single();
            Assert.AreEqual(OrderStatus.Submitted, stale.Status);

            Assert.AreEqual(100, fill(start.AddMinutes(3), 99.5m, 101, 99.9m).FillPrice);
        }

        // milliseconds after the order: a quote with a midpoint of 100, then a trade, then maybe another quote
        [TestCase(99.99, true, false, true)]
        [TestCase(100, true, false, false)]
        [TestCase(100.01, true, false, false)]
        // the trade was before the order
        [TestCase(99.99, false, false, false)]
        // the midpoint moved to 101 after the trade
        [TestCase(100.5, true, true, false)]
        public void MidPriceOrderFillsWithTicks(decimal tradePrice, bool tradeAfterOrder, bool quoteAfterTrade, bool shouldFill)
        {
            var config = CreateTickConfig(Symbols.SPY);
            var equity = CreateEquity(config);
            var start = new DateTime(2015, 6, 5, 11, 0, 0);
            var order = CreateMidPriceOrder(10, 105, tradeAfterOrder ? start : start.AddMilliseconds(3));

            OrderEvent result = null;
            void Send(int milliseconds, Tick tick)
            {
                TimeKeeper.SetUtcDateTime(start.AddMilliseconds(milliseconds).ConvertToUtc(TimeZones.NewYork));
                equity.Update(new[] { tick }, typeof(Tick), false);
                result = new EquityFillModel().Fill(new FillModelParameters(equity, order, new MockSubscriptionDataConfigProvider(config), Time.OneHour, null)).Single();
            }
            void Quote(int milliseconds, decimal bid) => Send(milliseconds, new Tick(start.AddMilliseconds(milliseconds), Symbols.SPY, bid, bid + 0.2m));

            Quote(1, 99.9m);
            Assert.AreEqual(OrderStatus.Submitted, result.Status);
            Send(2, new Tick(start.AddMilliseconds(2), Symbols.SPY, "", Exchange.ARCA, 100, tradePrice));
            if (quoteAfterTrade)
            {
                Assert.AreEqual(OrderStatus.Submitted, result.Status);
                Quote(4, 100.9m);
            }

            Assert.AreEqual(shouldFill ? OrderStatus.Filled : OrderStatus.Submitted, result.Status);
            Assert.AreEqual(shouldFill ? 100 : 0, result.FillPrice);
        }

        // the bar closes with a bid of 99.9 and an ask of 100.1. The limit price itself is good enough, there's no queue to wait in
        [TestCase(10, 105, 100.1)]
        [TestCase(10, 100.1, 100.1)]
        [TestCase(10, 100.09, 0)]
        [TestCase(-10, 95, 99.9)]
        [TestCase(-10, 99.9, 99.9)]
        [TestCase(-10, 99.91, 0)]
        public void ImmediateOrderFillsWhereAMarketOrderWouldOrIsCanceled(int quantity, decimal limitPrice, decimal expectedPrice)
        {
            var time = new DateTime(2015, 6, 5, 11, 0, 0);
            foreach (var model in new FillModel[] { new EquityFillModel(), new ImmediateFillModel() })
            {
                foreach (var timeInForce in new[] { TimeInForce.ImmediateOrCancel, TimeInForce.FillOrKill })
                {
                    var (_, fill) = ImmediateSetup(model, timeInForce, quantity, limitPrice, time);

                    // at the very moment it's sent
                    var result = fill(time, 99.9m).Single();

                    Assert.AreEqual(expectedPrice == 0 ? OrderStatus.Canceled : OrderStatus.Filled, result.Status, $"{model.GetType().Name} {timeInForce}");
                    Assert.AreEqual(expectedPrice, result.FillPrice);
                    Assert.AreEqual(expectedPrice == 0 ? 0 : quantity, result.FillQuantity);
                    Assert.AreEqual(OrderType.Limit, result.OrderType);
                    if (expectedPrice == 0)
                    {
                        StringAssert.Contains(timeInForce == TimeInForce.FillOrKill ? "fill or kill" : "immediate or cancel", result.Message);
                    }
                }
            }
        }

        // the ask is 100.1 and the slippage 0.1: with it the price is 100.2
        [TestCase(100.19, false)]
        [TestCase(100.2, true)]
        public void ImmediateOrderPriceIncludesSlippage(decimal limitPrice, bool shouldFill)
        {
            var time = new DateTime(2015, 6, 5, 11, 0, 0);
            var (equity, fill) = ImmediateSetup(new EquityFillModel(), TimeInForce.ImmediateOrCancel, 10, limitPrice, time);
            equity.SlippageModel = new TestSlippageModel();

            var result = fill(time, 99.9m).Single();

            Assert.AreEqual(shouldFill ? OrderStatus.Filled : OrderStatus.Canceled, result.Status);
            Assert.AreEqual(shouldFill ? 100.2m : 0, result.FillPrice);
        }

        [Test]
        public void ImmediateOrderWithAPartialFill()
        {
            var time = new DateTime(2015, 6, 5, 11, 0, 0);

            var (_, fill) = ImmediateSetup(new PartialMarketFillModel(), TimeInForce.ImmediateOrCancel, 10, 105, time);
            var events = fill(time, 99.9m);
            Assert.AreEqual(2, events.Count);
            Assert.AreEqual(OrderStatus.PartiallyFilled, events[0].Status);
            Assert.AreEqual(4, events[0].FillQuantity);
            Assert.AreEqual(100.1m, events[0].FillPrice);
            Assert.AreEqual(OrderStatus.Canceled, events[1].Status);
            Assert.AreEqual(0, events[1].FillQuantity);
            StringAssert.Contains("4 of 10", events[1].Message);

            // all or nothing
            (_, fill) = ImmediateSetup(new PartialMarketFillModel(), TimeInForce.FillOrKill, 10, 105, time);
            var canceled = fill(time, 99.9m).Single();
            Assert.AreEqual(OrderStatus.Canceled, canceled.Status);
            Assert.AreEqual(0, canceled.FillQuantity);
        }

        // like market orders, also if the order asks for more: IB ignores that setting for them
        [TestCase("08:00", true, false)]
        [TestCase("08:00", false, false)]
        [TestCase("17:00", true, false)]
        [TestCase("11:00", true, true)]
        [TestCase("11:00", false, true)]
        public void ImmediateOrderOnlyWorksInRegularHours(string timeOfDay, bool outsideRegularTradingHours, bool shouldFill)
        {
            var time = new DateTime(2015, 6, 5).Add(TimeSpan.Parse(timeOfDay, CultureInfo.InvariantCulture));
            var (_, fill) = ImmediateSetup(new EquityFillModel(), TimeInForce.ImmediateOrCancel, 10, 105, time, outsideRegularTradingHours);

            var result = fill(time, 99.9m).Single();

            Assert.AreEqual(shouldFill ? OrderStatus.Filled : OrderStatus.Submitted, result.Status);
            Assert.AreEqual(shouldFill ? 100.1m : 0, result.FillPrice);
        }

        [Test]
        public void ImmediateOrderIsDecidedByTheFirstPriceItGets()
        {
            var time = new DateTime(2015, 6, 5, 11, 0, 0);
            foreach (var (nextBid, expectedStatus) in new[] { (100.9m, OrderStatus.Filled), (104.9m, OrderStatus.Canceled) })
            {
                // the last price is five minutes old, a market order would wait for the next one
                var (_, fill) = ImmediateSetup(new EquityFillModel(), TimeInForce.ImmediateOrCancel, 10, 105, time.AddMinutes(5));
                Assert.AreEqual(OrderStatus.Submitted, fill(time, 99.9m, time.AddMinutes(5)).Single().Status);

                var result = fill(time.AddMinutes(6), nextBid).Single();
                Assert.AreEqual(expectedStatus, result.Status);
                Assert.AreEqual(expectedStatus == OrderStatus.Filled ? nextBid + 0.2m : 0, result.FillPrice);
            }
        }

        [TestCase(100.1, true)]
        [TestCase(100.09, false)]
        public void ImmediateOrderFillsWithTicks(decimal limitPrice, bool shouldFill)
        {
            var config = CreateTickConfig(Symbols.SPY);
            var equity = CreateEquity(config);
            var time = new DateTime(2015, 6, 5, 11, 0, 0);
            TimeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));
            equity.Update(new[] { new Tick(time, Symbols.SPY, 99.9m, 100.1m) }, typeof(Tick), false);
            var order = new LimitOrder(Symbols.SPY, 10, limitPrice, time.ConvertToUtc(TimeZones.NewYork), "", new OrderProperties { TimeInForce = TimeInForce.FillOrKill })
                { Id = 7, Status = OrderStatus.Submitted };

            var result = new EquityFillModel().Fill(new FillModelParameters(equity, order, new MockSubscriptionDataConfigProvider(config), Time.OneHour, null)).Single();

            Assert.AreEqual(shouldFill ? OrderStatus.Filled : OrderStatus.Canceled, result.Status);
            Assert.AreEqual(shouldFill ? 100.1m : 0, result.FillPrice);
        }

        // it takes the quote, not the trade that came after it
        [TestCase(10, 100.1)]
        [TestCase(-10, 99.9)]
        public void ImmediateOrderFillsAtTheQuoteAfterATrade(int quantity, decimal expectedPrice)
        {
            var time = new DateTime(2015, 6, 5, 11, 0, 0);
            var (equity, configProvider, order) = ImmediateSetupCore(CreateTickConfig(Symbols.SPY, extendedHours: true), TimeInForce.ImmediateOrCancel, quantity,
                quantity > 0 ? 105 : 95, time, false);
            TimeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));
            equity.Update(new[] { new Tick(time.AddSeconds(-2), Symbols.SPY, 99.9m, 100.1m), new Tick(time.AddSeconds(-1), Symbols.SPY, "", "", 1, 100.04m) }, typeof(Tick), false);

            var result = new EquityFillModel().Fill(new FillModelParameters(equity, order, configProvider, Time.OneHour, null)).Single();

            Assert.AreEqual(OrderStatus.Filled, result.Status);
            Assert.AreEqual(expectedPrice, result.FillPrice);
        }

        /// <returns>The equity, and a function that sends it the minute quote bar which ends at the given time, by its closing bid, and returns what
        /// happens to the order then, or at a later time</returns>
        private (Equity Equity, ImmediateFill Fill) ImmediateSetup(FillModel model, TimeInForce timeInForce, int quantity, decimal limitPrice, DateTime orderTime,
            bool outsideRegularTradingHours = false)
        {
            var config = CreateTradeBarConfig(Symbols.SPY);
            var (equity, configProvider, order) = ImmediateSetupCore(config, timeInForce, quantity, limitPrice, orderTime, outsideRegularTradingHours);
            configProvider.SubscriptionDataConfigs.Add(new SubscriptionDataConfig(config, typeof(QuoteBar)));

            return (equity, (barEnd, bid, now) =>
            {
                TimeKeeper.SetUtcDateTime((now ?? barEnd).ConvertToUtc(TimeZones.NewYork));
                var barTime = barEnd.AddMinutes(-1);
                // the trades and the other quotes of the bar don't matter
                equity.SetMarketPrice(new TradeBar(barTime, Symbols.SPY, 100, 200, 1, 150, 100, Time.OneMinute));
                equity.SetMarketPrice(new QuoteBar(barTime, Symbols.SPY, new Bar(150, 200, 1, bid), 1, new Bar(160, 200, 1, bid + 0.2m), 1, Time.OneMinute));
                return model.Fill(new FillModelParameters(equity, order, configProvider, Time.OneMinute, null)).ToList();
            });
        }

        private (Equity Equity, MockSubscriptionDataConfigProvider ConfigProvider, LimitOrder Order) ImmediateSetupCore(SubscriptionDataConfig config, TimeInForce timeInForce,
            int quantity, decimal limitPrice, DateTime orderTime, bool outsideRegularTradingHours)
        {
            // with the extended hours
            var exchangeHours = MarketHoursDatabase.FromDataFolder().GetExchangeHours(Market.USA, Symbols.SPY, SecurityType.Equity);
            var equity = new Equity(exchangeHours, config, new Cash(Currencies.USD, 0, 1m), SymbolProperties.GetDefault(Currencies.USD),
                ErrorCurrencyConverter.Instance, RegisteredSecurityDataTypesProvider.Null, Exchange.ARCA);
            equity.SetLocalTimeKeeper(TimeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));
            var order = new LimitOrder(Symbols.SPY, quantity, limitPrice, orderTime.ConvertToUtc(TimeZones.NewYork), "",
                new InteractiveBrokersOrderProperties { TimeInForce = timeInForce, OutsideRegularTradingHours = outsideRegularTradingHours }) { Id = 7, Status = OrderStatus.Submitted };
            return (equity, new MockSubscriptionDataConfigProvider(config), order);
        }

        private delegate List<OrderEvent> ImmediateFill(DateTime barEnd, decimal bid, DateTime? now = null);

        private class PartialMarketFillModel : EquityFillModel
        {
            public override OrderEvent MarketFill(Security asset, MarketOrder order)
            {
                var fill = base.MarketFill(asset, order);
                fill.FillQuantity = 4;
                fill.Status = OrderStatus.PartiallyFilled;
                return fill;
            }
        }

        private class TestSlippageModel : ISlippageModel
        {
            public decimal GetSlippageApproximation(Security asset, Order order) => 0.1m;
        }

        private static LimitOrder CreateMidPriceOrder(int quantity, decimal limitPrice, DateTime orderTime)
        {
            return new LimitOrder(Symbols.SPY, quantity, limitPrice, orderTime.ConvertToUtc(TimeZones.NewYork), "",
                new InteractiveBrokersOrderProperties { TimeInForce = TimeInForce.Day, MidPrice = true }) { Id = 7, Status = OrderStatus.Submitted };
        }

        private (Equity Equity, Func<DateTime, decimal, decimal, decimal, OrderEvent> Fill) MidPriceSetup(FillModel model, int quantity, decimal limitPrice, DateTime orderTime)
        {
            return MidPriceSetup(model, CreateMidPriceOrder(quantity, limitPrice, orderTime));
        }

        /// <returns>The equity, and a function that sends it a minute bar, by time, low, high and opening bid (0 for none), and returns what happens to the order</returns>
        private (Equity Equity, Func<DateTime, decimal, decimal, decimal, OrderEvent> Fill) MidPriceSetup(FillModel model, LimitOrder order)
        {
            var config = CreateTradeBarConfig(Symbols.SPY);
            var equity = CreateEquity(config);

            return (equity, (time, low, high, bid) =>
            {
                TimeKeeper.SetUtcDateTime(time.AddMinutes(1).ConvertToUtc(TimeZones.NewYork));
                equity.SetMarketPrice(new TradeBar(time, Symbols.SPY, 100.02m, high, low, high, 100, Time.OneMinute));
                if (bid != 0)
                {
                    // the quotes the bar closes with don't matter
                    equity.SetMarketPrice(new QuoteBar(time, Symbols.SPY, new Bar(bid, 200, 1, 150), 1, new Bar(bid + 0.2m, 200, 1, 160), 1, Time.OneMinute));
                }
                return model.Fill(new FillModelParameters(equity, order, new MockSubscriptionDataConfigProvider(config), Time.OneHour, null)).Single();
            });
        }

        [Test]
        public void PerformsLimitFillBuy()
        {
            var model = new EquityFillModel();
            var order = new LimitOrder(Symbols.SPY, 100, 101.5m, Noon);

            var parameters = GetFillModelParameters(order);

            var equity = parameters.Security;
            equity.SetLocalTimeKeeper(TimeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));
            equity.SetMarketPrice(new TradeBar(Noon, Symbols.SPY, 102m, 102m, 102m, 102m, 100));

            var fill = model.Fill(parameters).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            equity.SetMarketPrice(new TradeBar(Noon, Symbols.SPY, 102m, 103m, 101m, 102.3m, 100));

            fill = model.LimitFill(equity, order);

            // this fills worst case scenario, so it's at the limit price
            Assert.AreEqual(order.Quantity, fill.FillQuantity);
            Assert.AreEqual(order.LimitPrice, fill.FillPrice);
            Assert.AreEqual(OrderStatus.Filled, fill.Status);
        }

        [Test]
        public void PerformsLimitFillSell()
        {
            var model = new EquityFillModel();
            var order = new LimitOrder(Symbols.SPY, -100, 101.5m, Noon);

            var parameters = GetFillModelParameters(order);

            var equity = parameters.Security;
            equity.SetLocalTimeKeeper(TimeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));
            equity.SetMarketPrice(new TradeBar(Noon, Symbols.SPY, 101m, 101m, 101m, 101m, 100));

            var fill = model.Fill(parameters).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            equity.SetMarketPrice(new TradeBar(Noon, Symbols.SPY, 101m, 103m, 101m, 102.3m, 100));

            fill = model.LimitFill(equity, order);

            // this fills worst case scenario, so it's at the limit price
            Assert.AreEqual(order.Quantity, fill.FillQuantity);
            Assert.AreEqual(order.LimitPrice, fill.FillPrice);
            Assert.AreEqual(OrderStatus.Filled, fill.Status);
        }

        [TestCase(100, 290.50)]
        [TestCase(-100, 291.50)]
        public void PerformsLimitFillWithTickTradeData(decimal orderQuantity, decimal limitPrice)
        {
            var fillModel = new EquityFillModel();

            var configTick = CreateTickConfig(Symbols.SPY);
            var equity = CreateEquity(configTick);

            var time = new DateTime(2018, 9, 24, 9, 30, 0);
            var timeKeeper = new TimeKeeper(time.ConvertToUtc(TimeZones.NewYork), TimeZones.NewYork);
            equity.SetLocalTimeKeeper(timeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));

            // The order will not fill with this price
            var tradeTick = new Tick { TickType = TickType.Trade, Time = time, Value = 291m };
            equity.SetMarketPrice(tradeTick);

            time += TimeSpan.FromMinutes(1);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));

            var order = new LimitOrder(Symbols.SPY, orderQuantity, limitPrice, time.ConvertToUtc(TimeZones.NewYork));

            var fill = fillModel.Fill(new FillModelParameters(
                equity,
                order,
                new MockSubscriptionDataConfigProvider(configTick),
                Time.OneHour,
                null)).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            time += TimeSpan.FromMinutes(2);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));

            // Create a series of prices where the last value will not fill
            // and the fill model needs to use the minimum/maximum instead
            var trades = new[] { 0m, -0.1m, 0m, 0.1m, 0m }
                .Select(delta => new Tick 
                    { 
                        TickType = TickType.Trade,
                        Time = time, 
                        Value = limitPrice - delta * Math.Sign(orderQuantity)
                    })
                .ToList();

            equity.Update(trades, typeof(Tick));

            fill = fillModel.LimitFill(equity, order);

            Assert.AreEqual(OrderStatus.Filled, fill.Status);
            Assert.AreEqual(order.Quantity, fill.FillQuantity);
            Assert.AreEqual(limitPrice, fill.FillPrice);
        }

        [TestCase(100, 290.50)]
        [TestCase(-100, 291.50)]
        public void LimitOrderDoesNotFillUsingQuoteBar(decimal orderQuantity, decimal limitPrice)
        {
            var time = new DateTime(2018, 9, 24, 9, 30, 0);
            var timeKeeper = new TimeKeeper(time.ConvertToUtc(TimeZones.NewYork), TimeZones.NewYork);

            var fillModel = new EquityFillModel();
            var order = new LimitOrder(Symbols.SPY, orderQuantity, limitPrice, time.ConvertToUtc(TimeZones.NewYork));

            var parameters = GetFillModelParameters(order);
            
            var equity = parameters.Security;
            equity.SetLocalTimeKeeper(timeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));

            // The order will not fill with these prices
            var tradeBar = new TradeBar(time.AddMinutes(-10), Symbols.SPY, 291m, 291m, 291m, 291m, 12345);
            equity.SetMarketPrice(tradeBar);

            var fill = fillModel.Fill(parameters).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            time += TimeSpan.FromMinutes(2);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));
            
            var quoteBar = new QuoteBar(time, Symbols.SPY, 
                new Bar(290m, 292m, 289m, 291m), 12345,
                new Bar(290m, 292m, 289m, 291m), 12345);
            equity.SetMarketPrice(quoteBar);

            fill = fillModel.LimitFill(equity, order);

            // Limit orders don't fill with QuoteBar:
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);
        }

        [TestCase(100, 290.50)]
        [TestCase(-100, 291.50)]
        public void LimitOrderDoesNotFillUsingTickTypeQuote(decimal orderQuantity, decimal limitPrice)
        {
            var time = new DateTime(2018, 9, 24, 9, 30, 0);
            var timeKeeper = new TimeKeeper(time.ConvertToUtc(TimeZones.NewYork), TimeZones.NewYork);

            var fillModel = new EquityFillModel();
            var order = new LimitOrder(Symbols.SPY, orderQuantity, limitPrice, time.ConvertToUtc(TimeZones.NewYork));

            var configTick = CreateTickConfig(Symbols.SPY);
            var equity = CreateEquity(configTick);

            equity.SetLocalTimeKeeper(timeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));

            // The order will not fill with this price
            var tradeTick = new Tick { TickType = TickType.Trade, Time = time, Value = 291m };
            equity.SetMarketPrice(tradeTick);

            var fill = fillModel.Fill(new FillModelParameters(
                equity,
                order,
                new MockSubscriptionDataConfigProvider(configTick),
                Time.OneHour,
                null)).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            time += TimeSpan.FromMinutes(2);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));

            var price = limitPrice - 0.1m * Math.Sign(orderQuantity);
            var quoteTick = new Tick { TickType = TickType.Quote, Time = time, BidPrice = price, AskPrice = price };
            equity.SetMarketPrice(quoteTick);
            
            fill = fillModel.LimitFill(equity, order);

            // Limit orders don't fill with TickType.Quote:
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);
        }

        [TestCase(100, 290.50)]
        [TestCase(-100, 291.50)]
        public void LimitOrderFillsAtLimitPriceWithFavorableGap(decimal orderQuantity, decimal limitPrice)
        {
            // See https://github.com/QuantConnect/Lean/issues/963

            var time = new DateTime(2018, 9, 24, 9, 30, 0);
            var timeKeeper = new TimeKeeper(time.ConvertToUtc(TimeZones.NewYork), TimeZones.NewYork);

            var fillModel = new EquityFillModel();
            var order = new LimitOrder(Symbols.SPY, orderQuantity, limitPrice, time.ConvertToUtc(TimeZones.NewYork));

            var parameters = GetFillModelParameters(order);

            var equity = parameters.Security;
            equity.SetLocalTimeKeeper(timeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));

            // The order will not fill with these prices
            equity.SetMarketPrice(new TradeBar(time.AddMinutes(-10), Symbols.SPY, 291m, 291m, 291m, 291m, 12345));

            var fill = fillModel.Fill(parameters).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            time += TimeSpan.FromMinutes(2);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));

            var tradeBar = Math.Sign(orderQuantity) switch
            { 
                1 => new TradeBar(time, Symbols.SPY, limitPrice + 1, limitPrice + 1, limitPrice - 2, limitPrice + 1, 12345),
                -1 => new TradeBar(time, Symbols.SPY, limitPrice - 1, limitPrice + 2, limitPrice - 1, limitPrice - 1, 12345),
            };

            equity.SetMarketPrice(tradeBar);

            fill = fillModel.LimitFill(equity, order);

            // this fills worst case scenario, so it's at the limit price
            Assert.AreEqual(order.Quantity, fill.FillQuantity);
            Assert.AreEqual(limitPrice, fill.FillPrice);
            Assert.AreEqual(OrderStatus.Filled, fill.Status);
        }

        [TestCase(100, 290.50)]
        [TestCase(-100, 291.50)]
        public void LimitOrderFillsAtOpenWithFavorableGap(decimal orderQuantity, decimal limitPrice)
        {
            // See https://github.com/QuantConnect/Lean/issues/7052

            var time = new DateTime(2018, 9, 24, 9, 30, 0);
            var timeKeeper = new TimeKeeper(time.ConvertToUtc(TimeZones.NewYork), TimeZones.NewYork);

            var fillModel = new EquityFillModel();
            var order = new LimitOrder(Symbols.SPY, orderQuantity, limitPrice, time.ConvertToUtc(TimeZones.NewYork));

            var parameters = GetFillModelParameters(order);

            var equity = parameters.Security;
            equity.SetLocalTimeKeeper(timeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));

            // The order will not fill with these prices
            equity.SetMarketPrice(new TradeBar(time.AddMinutes(-10), Symbols.SPY, 291m, 291m, 291m, 291m, 12345));

            var fill = fillModel.Fill(parameters).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            time += TimeSpan.FromMinutes(2);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));

            // The Gap TradeBar has all prices below/above the limit price
            var open = limitPrice - Math.Sign(orderQuantity);
            var gapTradeBar = Math.Sign(orderQuantity) switch
            {
                1 => new TradeBar(time, Symbols.SPY, open, limitPrice - 1, limitPrice - 2, limitPrice - 1, 12345),
                -1 => new TradeBar(time, Symbols.SPY, open, limitPrice + 2, limitPrice + 1, limitPrice + 1, 12345),
            };

            equity.SetMarketPrice(gapTradeBar);

            fill = fillModel.LimitFill(equity, order);

            // This fills at the open since all prices are below/above the limit price
            Assert.AreEqual(order.Quantity, fill.FillQuantity);
            Assert.AreNotEqual(limitPrice, fill.FillPrice);
            Assert.AreEqual(open, fill.FillPrice);
            Assert.AreEqual(OrderStatus.Filled, fill.Status);
        }

        [TestCase(100, 290.50)]
        [TestCase(-100, 291.50)]
        public void LimitOrderDoesNotFillUsingDataBeforeSubmitTime(decimal orderQuantity, decimal limitPrice)
        {
            var time = new DateTime(2018, 9, 24, 9, 30, 0);
            var timeKeeper = new TimeKeeper(time.ConvertToUtc(TimeZones.NewYork), TimeZones.NewYork);

            var fillModel = new EquityFillModel();
            var order = new LimitOrder(Symbols.SPY, orderQuantity, limitPrice, time.ConvertToUtc(TimeZones.NewYork));

            var parameters = GetFillModelParameters(order);
            var equity = parameters.Security;

            equity.SetLocalTimeKeeper(timeKeeper.GetLocalTimeKeeper(TimeZones.NewYork));

            var tradeBar = new TradeBar(time.AddMinutes(-10), Symbols.SPY, 290m, 292m, 289m, 291m, 12345);
            equity.SetMarketPrice(tradeBar);

            time += TimeSpan.FromMinutes(1);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));

            var fillForwardBar = (TradeBar)tradeBar.Clone(true);
            equity.SetMarketPrice(fillForwardBar);

            var fill = fillModel.Fill(parameters).Single();

            // Do not fill on stale data
            Assert.AreEqual(0, fill.FillQuantity);
            Assert.AreEqual(0, fill.FillPrice);
            Assert.AreEqual(OrderStatus.None, fill.Status);

            time += TimeSpan.FromMinutes(1);
            timeKeeper.SetUtcDateTime(time.ConvertToUtc(TimeZones.NewYork));

            tradeBar = new TradeBar(time, Symbols.SPY, 291m, 292m, 289m, 291m, 12345);
            equity.SetMarketPrice(tradeBar);

            fill = fillModel.LimitFill(equity, order);

            Assert.AreEqual(orderQuantity, fill.FillQuantity);
            Assert.AreEqual(limitPrice, fill.FillPrice);
            Assert.AreEqual(OrderStatus.Filled, fill.Status);
            Assert.AreEqual(0, fill.OrderFee.Value.Amount);
        }
    }
}
