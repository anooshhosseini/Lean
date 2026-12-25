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
using System.Linq;
using NUnit.Framework;
using QuantConnect.Data;
using QuantConnect.Data.Market;
using QuantConnect.Indicators;
using QuantConnect.Orders;
using QuantConnect.Orders.Fills;
using QuantConnect.Orders.Slippage;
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
