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

using Moq;
using NUnit.Framework;

using QuantConnect.Brokerages;
using QuantConnect.Data.Market;
using QuantConnect.Orders;
using QuantConnect.Securities;
using QuantConnect.Data;
using QuantConnect.Securities.Option;
using QuantConnect.Securities.Forex;
using QuantConnect.Tests.Engine.DataFeeds;
using QuantConnect.Securities.Cfd;

namespace QuantConnect.Tests.Common.Brokerages
{

    [TestFixture, Parallelizable(ParallelScope.All)]
    public class InteractiveBrokersBrokerageModelTests
    {
        private readonly InteractiveBrokersBrokerageModel _interactiveBrokersBrokerageModel = new InteractiveBrokersBrokerageModel();

        [TestCaseSource(nameof(GetUnsupportedOptions))]
        public void CannotSubmitOrder_IndexOptionExercise(Security security)
        {
            var order = new Mock<OptionExerciseOrder>();
            order.Setup(x => x.Type).Returns(OrderType.OptionExercise);

            var canSubmit = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order.Object, out var message);

            Assert.IsFalse(canSubmit, message.Message);
            Assert.AreEqual(BrokerageMessageType.Warning, message.Type);
            Assert.AreEqual("NotSupported", message.Code);
            StringAssert.Contains("exercises for index and cash-settled options", message.Message);
        }

        [TestCaseSource(nameof(GetForexOrderTestCases))]
        public void CanSubmitOrder_ForexWithinAllowableOrderSize(Forex security, decimal quantity, bool shouldSubmit)
        {
            var order = new MarketOrder(security.Symbol, quantity, new DateTime(2023, 1, 20));

            var canSubmit = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message);

            Assert.AreEqual(shouldSubmit, canSubmit);

            if (shouldSubmit)
            {
                Assert.IsNull(message);
            }
            else
            {
                Assert.AreEqual(BrokerageMessageType.Warning, message.Type);
                Assert.AreEqual("OrderSizeLimit", message.Code);
                StringAssert.Contains("minimum and maximum limits for the allowable order size are", message.Message);
            }
        }

        [TestCase("SPY", SecurityType.Option)]
        [TestCase("SPX", SecurityType.IndexOption)]
        [TestCase("ES", SecurityType.FutureOption)]
        public void CannotSubmitMOCOrdersForOptions(string ticker, SecurityType securityType)
        {
            var algo = new AlgorithmStub();
            var security = algo.AddSecurity(securityType, ticker);
            if (securityType == SecurityType.FutureOption)
            {
                var underlyingFuture = Symbol.CreateFuture(
                QuantConnect.Securities.Futures.Indices.SP500EMini,
                Market.CME,
                new DateTime(2021, 3, 19));

                var futureOption = Symbol.CreateOption(underlyingFuture,
                    Market.CME,
                    OptionStyle.American,
                    OptionRight.Call,
                    2550m,
                    new DateTime(2021, 3, 19));

                security = new QuantConnect.Securities.FutureOption.FutureOption(
                    futureOption,
                    MarketHoursDatabase.FromDataFolder().GetExchangeHours(Market.CME, futureOption, futureOption.SecurityType),
                    new Cash("USD", 100000m, 1m),
                    new OptionSymbolProperties(string.Empty, "USD", 1m, 0.01m, 1m),
                    new CashBook(),
                    new RegisteredSecurityDataTypesProvider(),
                    new SecurityCache(),
                    null);
            }

            var order = new MarketOnCloseOrder(security.Symbol, 1, DateTime.UtcNow);
            var result = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message);
            Assert.IsFalse(result);
            var expectedMessage = "InteractiveBrokers does not support Market-on-Close orders for other security types different than Future and Equity.";
            Assert.AreEqual(expectedMessage, message.Message);
        }

        [TestCase("EURGBP", SecurityType.Forex)]
        public void CannotSubmitMOCOrdersForForexAndCfd(string ticker, SecurityType securityType)
        {
            var algo = new AlgorithmStub();
            var security = algo.AddSecurity(securityType, ticker);

            var order = new MarketOnCloseOrder(security.Symbol, 1, DateTime.UtcNow);
            var result = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message);
            Assert.IsFalse(result);
            var expectedMessage = "InteractiveBrokers does not support Market-on-Close orders for other security types different than Future and Equity.";
            Assert.AreEqual(expectedMessage, message.Message);
        }

        [TestCase("EURGBP", SecurityType.Forex)]
        [TestCase("ES", SecurityType.Future)]
        public void CannotSubmitMOOOrdersForForexCfdAndFutureOrders(string ticker, SecurityType securityType)
        {
            var algo = new AlgorithmStub();
            var security = algo.AddSecurity(securityType, ticker);

            var order = new MarketOnOpenOrder(security.Symbol, 1, DateTime.UtcNow);
            var result = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message);
            Assert.IsFalse(result);
            var expectedMessage = $"The broker does not support Market-on-Open orders for security type {security.Type}";
            Assert.AreEqual(expectedMessage, message.Message);
        }

        [TestCase("SPY", SecurityType.Option)]
        [TestCase("SPY", SecurityType.Equity)]
        [TestCase("DE10YBEUR", SecurityType.Cfd)]
        public void CanSubmitMOOOrdersForOptionAndEquity(string ticker, SecurityType securityType)
        {
            var algo = new AlgorithmStub();
            var security = algo.AddSecurity(securityType, ticker);

            var order = new MarketOnOpenOrder(security.Symbol, 1, DateTime.UtcNow);
            var result = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out _);
            Assert.IsTrue(result);
        }

        [TestCase(SecurityType.Equity, OrderType.Limit, "07:20", true)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "16:05", true)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "09:29", false)]
        [TestCase(SecurityType.Equity, OrderType.MarketOnOpen, "07:20", true)]
        [TestCase(SecurityType.Equity, OrderType.Market, "07:20", false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "07:20", false)]
        [TestCase(SecurityType.Option, OrderType.Limit, "07:20", false)]
        [TestCase(SecurityType.Future, OrderType.Limit, "07:20", false)]
        public void OnOpenTimeInForceIsForEquityLimitOrders(SecurityType securityType, OrderType orderType, string localTime, bool shouldSubmit)
        {
            var security = new AlgorithmStub().AddSecurity(securityType, securityType == SecurityType.Future ? "ES" : "SPY");
            // a Friday
            var time = (new DateTime(2026, 12, 18) + TimeSpan.Parse(localTime, CultureInfo.InvariantCulture)).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));
            var properties = new InteractiveBrokersOrderProperties { TimeInForce = TimeInForce.OnOpen };
            Order order = orderType switch
            {
                OrderType.Limit => new LimitOrder(security.Symbol, 1, 100, time, properties: properties),
                OrderType.Market => new MarketOrder(security.Symbol, 1, time, properties: properties),
                OrderType.MarketOnOpen => new MarketOnOpenOrder(security.Symbol, 1, time, properties: properties),
                _ => new StopMarketOrder(security.Symbol, 1, 100, time, properties: properties)
            };

            Assert.AreEqual(shouldSubmit, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message), message?.Message);
            Assert.AreEqual(shouldSubmit, message == null);
        }

        [TestCase(SecurityType.Equity, OrderType.Limit, true)]
        [TestCase(SecurityType.Equity, OrderType.MarketOnClose, true)]
        [TestCase(SecurityType.Equity, OrderType.MarketOnOpen, false)]
        [TestCase(SecurityType.Equity, OrderType.Market, false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, false)]
        [TestCase(SecurityType.Option, OrderType.Limit, false)]
        [TestCase(SecurityType.Future, OrderType.Limit, false)]
        public void OnCloseTimeInForceIsForEquityLimitOrders(SecurityType securityType, OrderType orderType, bool shouldSubmit)
        {
            var security = new AlgorithmStub().AddSecurity(securityType, securityType == SecurityType.Future ? "ES" : "SPY");
            // a Friday
            var time = new DateTime(2026, 12, 18, 7, 20, 0).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));
            var properties = new InteractiveBrokersOrderProperties { TimeInForce = TimeInForce.OnClose };
            Order order = orderType switch
            {
                OrderType.Limit => new LimitOrder(security.Symbol, 1, 100, time, properties: properties),
                OrderType.Market => new MarketOrder(security.Symbol, 1, time, properties: properties),
                OrderType.MarketOnOpen => new MarketOnOpenOrder(security.Symbol, 1, time, properties: properties),
                OrderType.MarketOnClose => new MarketOnCloseOrder(security.Symbol, 1, time, properties: properties),
                _ => new StopMarketOrder(security.Symbol, 1, 100, time, properties: properties)
            };

            Assert.AreEqual(shouldSubmit, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message), message?.Message);
            Assert.AreEqual(shouldSubmit, message == null);
        }

        [TestCase(SecurityType.Equity, OrderType.Limit, "Day", false, null, true)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "GoodTilCanceled", false, null, true)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "GoodTilDate", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "OnOpen", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "OnClose", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "Day", true, null, false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "Day", false, "Adaptive", false)]
        [TestCase(SecurityType.Equity, OrderType.Market, "Day", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "Day", false, null, false)]
        [TestCase(SecurityType.Option, OrderType.Limit, "Day", false, null, false)]
        [TestCase(SecurityType.Future, OrderType.Limit, "Day", false, null, false)]
        public void MidPriceIsForUsEquityLimitOrders(SecurityType securityType, OrderType orderType, string timeInForce, bool outsideRegularTradingHours,
            string algoStrategy, bool shouldSubmit)
        {
            var security = new AlgorithmStub().AddSecurity(securityType, securityType == SecurityType.Future ? "ES" : "SPY");
            // a Friday, early enough for limit on open and on close orders
            var time = new DateTime(2026, 12, 18, 7, 20, 0).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));

            Order CreateOrder(bool midPrice)
            {
                var properties = new InteractiveBrokersOrderProperties
                {
                    MidPrice = midPrice,
                    OutsideRegularTradingHours = outsideRegularTradingHours,
                    AlgoStrategy = algoStrategy,
                    TimeInForce = timeInForce switch
                    {
                        "Day" => TimeInForce.Day,
                        "GoodTilDate" => TimeInForce.GoodTilDate(time.AddDays(5)),
                        "OnOpen" => TimeInForce.OnOpen,
                        "OnClose" => TimeInForce.OnClose,
                        _ => TimeInForce.GoodTilCanceled
                    }
                };
                return orderType switch
                {
                    OrderType.Limit => new LimitOrder(security.Symbol, 1, 100, time, properties: properties),
                    OrderType.Market => new MarketOrder(security.Symbol, 1, time, properties: properties),
                    _ => new StopMarketOrder(security.Symbol, 1, 100, time, properties: properties)
                };
            }

            Assert.AreEqual(shouldSubmit, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, CreateOrder(true), out var message), message?.Message);
            Assert.AreEqual(shouldSubmit, message == null);
            if (!shouldSubmit)
            {
                StringAssert.StartsWith("IB MidPrice orders have to be Limit orders for US equities", message.Message);
            }
            // it's the MidPrice setting which isn't allowed
            Assert.IsTrue(_interactiveBrokersBrokerageModel.CanSubmitOrder(security, CreateOrder(false), out message), message?.Message);
        }

        [TestCase(SecurityType.Equity, OrderType.StopMarket, "Day", false, null, true)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "GoodTilCanceled", false, null, true)]
        // IB doesn't document these
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "GoodTilDate", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "Day", true, null, false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "OnOpen", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "ImmediateOrCancel", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "Day", false, "Adaptive", false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "Day", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.Market, "Day", false, null, false)]
        [TestCase(SecurityType.Equity, OrderType.TrailingStop, "Day", false, null, false)]
        [TestCase(SecurityType.Option, OrderType.StopMarket, "Day", false, null, false)]
        [TestCase(SecurityType.Future, OrderType.StopMarket, "Day", false, null, false)]
        public void MarketIfTouchedIsForUsEquityStopMarketOrders(SecurityType securityType, OrderType orderType, string timeInForce, bool outsideRegularTradingHours,
            string algoStrategy, bool shouldSubmit)
        {
            var security = new AlgorithmStub().AddSecurity(securityType, securityType == SecurityType.Future ? "ES" : "SPY");
            var time = new DateTime(2026, 12, 18, 11, 0, 0).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));
            var properties = new InteractiveBrokersOrderProperties
            {
                MarketIfTouched = true,
                OutsideRegularTradingHours = outsideRegularTradingHours,
                AlgoStrategy = algoStrategy,
                TimeInForce = timeInForce switch
                {
                    "Day" => TimeInForce.Day,
                    "GoodTilDate" => TimeInForce.GoodTilDate(new DateTime(2026, 12, 24)),
                    "OnOpen" => TimeInForce.OnOpen,
                    "ImmediateOrCancel" => TimeInForce.ImmediateOrCancel,
                    _ => TimeInForce.GoodTilCanceled
                }
            };
            Order order = orderType switch
            {
                OrderType.Limit => new LimitOrder(security.Symbol, 1, 95, time, properties: properties),
                OrderType.Market => new MarketOrder(security.Symbol, 1, time, properties: properties),
                OrderType.TrailingStop => new TrailingStopOrder(security.Symbol, 1, 95, 5, false, time, properties: properties),
                _ => new StopMarketOrder(security.Symbol, 1, 95, time, properties: properties)
            };

            Assert.AreEqual(shouldSubmit, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message), message?.Message);
            Assert.AreEqual(shouldSubmit, message == null);
        }

        [Test]
        public void MarketIfTouchedIsNotForBrackets()
        {
            var algorithm = new AlgorithmStub();
            var security = algorithm.AddEquity("SPY");
            var time = new DateTime(2026, 12, 18, 11, 0, 0).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));

            foreach (var isMarketIfTouched in new[] { true, false })
            {
                var entry = new SubmitOrderRequest(OrderType.StopMarket, SecurityType.Equity, security.Symbol, 1, 95, 0, time, "",
                    new InteractiveBrokersOrderProperties { MarketIfTouched = isMarketIfTouched });
                entry.Bracket(110, 90);
                var order = Order.CreateOrder(entry);

                Assert.IsNotNull(order.Contingency);
                Assert.AreEqual(!isMarketIfTouched, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message), message?.Message);
                if (isMarketIfTouched)
                {
                    StringAssert.StartsWith("IB market if touched orders have to be StopMarket orders", message.Message);
                }
            }
        }

        [TestCase(SecurityType.Equity, OrderType.TrailingStop, 95, false, 0.25, false, true)]
        [TestCase(SecurityType.Equity, OrderType.TrailingStop, 95, false, 0, false, true)]
        [TestCase(SecurityType.Equity, OrderType.TrailingStop, 95, false, -0.25, false, false)]
        // IB doesn't document these
        [TestCase(SecurityType.Equity, OrderType.TrailingStop, 95, true, 0.25, false, false)]
        [TestCase(SecurityType.Equity, OrderType.TrailingStop, 95, false, 0.25, true, false)]
        // held until its parent fills
        [TestCase(SecurityType.Equity, OrderType.TrailingStop, 0, false, 0.25, false, false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, 95, false, 0.25, false, false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, 95, false, 0.25, false, false)]
        [TestCase(SecurityType.Option, OrderType.TrailingStop, 95, false, 0.25, false, false)]
        [TestCase(SecurityType.Future, OrderType.TrailingStop, 95, false, 0.25, false, false)]
        public void TrailingStopLimitIsForUsEquityTrailingStopOrders(SecurityType securityType, OrderType orderType, decimal price, bool trailingAsPercentage,
            decimal limitOffset, bool outsideRegularTradingHours, bool shouldSubmit)
        {
            var security = new AlgorithmStub().AddSecurity(securityType, securityType == SecurityType.Future ? "ES" : "SPY");
            var time = new DateTime(2026, 12, 18, 11, 0, 0).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));

            foreach (var offset in new decimal?[] { limitOffset, null })
            {
                var properties = new InteractiveBrokersOrderProperties { TrailingStopLimitOffset = offset, OutsideRegularTradingHours = outsideRegularTradingHours };
                Order order = orderType switch
                {
                    OrderType.TrailingStop => new TrailingStopOrder(security.Symbol, -1, price, 0.05m, trailingAsPercentage, time, properties: properties),
                    OrderType.Limit => new LimitOrder(security.Symbol, -1, price, time, properties: properties),
                    _ => new StopMarketOrder(security.Symbol, -1, price, time, properties: properties)
                };

                // without the offset all of them are allowed
                var expected = shouldSubmit || !offset.HasValue;
                Assert.AreEqual(expected, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message), message?.Message);
                Assert.AreEqual(expected, message == null);
                if (!expected)
                {
                    StringAssert.StartsWith("Orders with TrailingStopLimitOffset have to be TrailingStop orders for US equities", message.Message);
                }
            }
        }

        [TestCase(SecurityType.Equity, OrderType.Limit, "11:00", false, "", true)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "09:30", false, "", true)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "15:59:59", false, "", true)]
        // the market is closed: nothing to fill against right away
        [TestCase(SecurityType.Equity, OrderType.Limit, "16:00", false, "can only be sent during regular trading hours", false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "08:00", false, "can only be sent during regular trading hours", false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "00:30", false, "can only be sent during regular trading hours", false)]
        // IB ignores that setting for them
        [TestCase(SecurityType.Equity, OrderType.Limit, "08:00", true, "outside regular trading hours: True", false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "11:00", true, "outside regular trading hours: True", false)]
        [TestCase(SecurityType.Equity, OrderType.Limit, "17:00", true, "outside regular trading hours: True", false)]
        [TestCase(SecurityType.Equity, OrderType.Market, "11:00", false, "only support Limit orders for US equities", false)]
        [TestCase(SecurityType.Equity, OrderType.StopMarket, "11:00", false, "only support Limit orders for US equities", false)]
        [TestCase(SecurityType.Option, OrderType.Limit, "11:00", false, "only support Limit orders for US equities", false)]
        [TestCase(SecurityType.Future, OrderType.Limit, "11:00", false, "only support Limit orders for US equities", false)]
        public void ImmediateOrdersAreForUsEquityLimitOrdersWhileTheMarketIsOpen(SecurityType securityType, OrderType orderType, string timeOfDay,
            bool outsideRegularTradingHours, string expectedMessage, bool shouldSubmit)
        {
            var security = new AlgorithmStub().AddSecurity(securityType, securityType == SecurityType.Future ? "ES" : "SPY");
            var time = new DateTime(2026, 12, 18).Add(TimeSpan.Parse(timeOfDay, CultureInfo.InvariantCulture)).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));

            foreach (var timeInForce in new[] { TimeInForce.ImmediateOrCancel, TimeInForce.FillOrKill })
            {
                var properties = new InteractiveBrokersOrderProperties { TimeInForce = timeInForce, OutsideRegularTradingHours = outsideRegularTradingHours };
                Order order = orderType switch
                {
                    OrderType.Limit => new LimitOrder(security.Symbol, 1, 100, time, properties: properties),
                    OrderType.Market => new MarketOrder(security.Symbol, 1, time, properties: properties),
                    _ => new StopMarketOrder(security.Symbol, 1, 100, time, properties: properties)
                };

                Assert.AreEqual(shouldSubmit, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message), message?.Message);
                Assert.AreEqual(shouldSubmit, message == null);
                if (!shouldSubmit)
                {
                    StringAssert.Contains(expectedMessage, message.Message);
                }
            }
        }

        [Test]
        public void ImmediateOrdersAreNotPartOfContingentOrders()
        {
            var security = new AlgorithmStub().AddEquity("SPY");
            var time = new DateTime(2026, 12, 18, 11, 0, 0).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));

            foreach (var (timeInForce, shouldSubmit) in new[] { (TimeInForce.Day, true), (TimeInForce.ImmediateOrCancel, false), (TimeInForce.FillOrKill, false) })
            {
                var order = new LimitOrder(security.Symbol, 1, 100, time, properties: new InteractiveBrokersOrderProperties { TimeInForce = timeInForce });
                order.Contingency = new OrderContingency(1, 2, []).WithLinks([new(1, ContingencyType.OneUpdatesOther)]);

                Assert.AreEqual(shouldSubmit, _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message), message?.Message);
                if (!shouldSubmit)
                {
                    StringAssert.Contains("contingent: True", message.Message);
                }
            }
        }

        [TestCase("2024-11-26 11:00", true)]
        [TestCase("2024-11-26 15:49", true)]
        [TestCase("2024-11-26 15:50", false)]
        [TestCase("2024-11-26 15:59", false)]
        // the market closes at 13:00
        [TestCase("2024-11-29 12:49", true)]
        [TestCase("2024-11-29 12:50", false)]
        public void LimitOnCloseOrdersCantBeUpdatedRightBeforeTheClose(string localTime, bool shouldUpdate)
        {
            var security = new AlgorithmStub().AddSecurity(SecurityType.Equity, "SPY");
            var time = DateTime.Parse(localTime, CultureInfo.InvariantCulture).ConvertToUtc(TimeZones.NewYork);
            security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));
            var request = new UpdateOrderRequest(time, 1, new UpdateOrderFields { LimitPrice = 101 });

            var order = new LimitOrder(security.Symbol, 1, 100, time.AddHours(-2), properties: new InteractiveBrokersOrderProperties { TimeInForce = TimeInForce.OnClose });
            Assert.AreEqual(shouldUpdate, _interactiveBrokersBrokerageModel.CanUpdateOrder(security, order, request, out var message));
            Assert.AreEqual(shouldUpdate, message == null);

            // a plain limit order isn't affected
            order = new LimitOrder(security.Symbol, 1, 100, time.AddHours(-2), properties: new InteractiveBrokersOrderProperties());
            Assert.IsTrue(_interactiveBrokersBrokerageModel.CanUpdateOrder(security, order, request, out _));
        }

        [TestCase(OrderType.ComboLegLimit, 2, true)]
        [TestCase(OrderType.ComboLimit, 4, true)]
        [TestCase(OrderType.ComboLegLimit, 4, false)]
        public void CanSubmitComboOrdersWithExpectedLegValidation(OrderType orderType, int legCount, bool shouldSubmit)
        {
            var algo = new AlgorithmStub();
            var security = algo.AddSecurity(SecurityType.Option, "SPY");
            var groupOrderManager = new GroupOrderManager(1, legCount, 1, 100m);

            Order order = orderType switch
            {
                OrderType.ComboLimit => new ComboLimitOrder(security.Symbol, 1, 100m, DateTime.UtcNow, groupOrderManager),
                OrderType.ComboLegLimit => new ComboLegLimitOrder(security.Symbol, 1, 100m, DateTime.UtcNow, groupOrderManager),
                _ => throw new ArgumentOutOfRangeException(nameof(orderType), orderType, "Unexpected combo order type")
            };

            var canSubmit = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out var message);
            Assert.AreEqual(shouldSubmit, canSubmit);

            if (shouldSubmit)
            {
                Assert.IsNull(message);
            }
            else
            {
                Assert.AreEqual(BrokerageMessageType.Warning, message.Type);
                Assert.AreEqual("NotSupported", message.Code);
                StringAssert.Contains("does not support four-leg ComboLegLimit orders", message.Message);
            }
        }

        [TestCase("ES", SecurityType.Future)]
        [TestCase("SPY", SecurityType.Equity)]
        [TestCase("DE10YBEUR", SecurityType.Cfd)]
        public void CanSubmitMOCOrdersForFutureAndEquity(string ticker, SecurityType securityType)
        {
            var algo = new AlgorithmStub();
            var security = algo.AddSecurity(securityType, ticker);

            var order = new MarketOnCloseOrder(security.Symbol, 1, DateTime.UtcNow);
            var result = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out _);
            Assert.IsTrue(result);
        }

        [TestCase(OrderType.Market, true, true)]
        [TestCase(OrderType.Limit, true, true)]
        [TestCase(OrderType.Market, false, false)]
        [TestCase(OrderType.Limit, false, false)]
        [TestCase(OrderType.MarketOnOpen, true, false)]
        [TestCase(OrderType.StopMarket, true, false)]
        public void AlgoOrdersAreMarketOrLimitDayOrders(OrderType orderType, bool day, bool shouldSubmit)
        {
            var security = new AlgorithmStub().AddEquity("SPY");
            Order CreateOrder(string algoStrategy)
            {
                var properties = new InteractiveBrokersOrderProperties
                {
                    AlgoStrategy = algoStrategy,
                    TimeInForce = day ? TimeInForce.Day : TimeInForce.GoodTilCanceled
                };
                // Friday 7:20 New York time, when market on open orders are allowed
                var time = new DateTime(2026, 12, 18, 12, 20, 0);
                security.SetLocalTimeKeeper(new LocalTimeKeeper(time, TimeZones.NewYork));
                return orderType switch
                {
                    OrderType.Market => new MarketOrder(security.Symbol, 1, time, properties: properties),
                    OrderType.Limit => new LimitOrder(security.Symbol, 1, 100, time, properties: properties),
                    OrderType.MarketOnOpen => new MarketOnOpenOrder(security.Symbol, 1, time, properties: properties),
                    _ => new StopMarketOrder(security.Symbol, 1, 100, time, properties: properties)
                };
            }

            var canSubmit = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, CreateOrder("Adaptive"), out var message);

            Assert.AreEqual(shouldSubmit, canSubmit, message?.Message);
            if (!shouldSubmit)
            {
                Assert.AreEqual("NotSupported", message.Code);
                StringAssert.Contains("Adaptive", message.Message);
            }
            // the same order without an algo is not affected
            Assert.IsTrue(_interactiveBrokersBrokerageModel.CanSubmitOrder(security, CreateOrder(string.Empty), out message), message?.Message);
        }

        [TestCase(AccountType.Cash, 1)]
        [TestCase(AccountType.Margin, 10)]
        public void GetsCorrectLeverageForCfds(AccountType accountType, decimal expectedLeverage)
        {
            var brokerageModel = new InteractiveBrokersBrokerageModel(accountType);
            var security = new Cfd(Symbols.DE10YBEUR,
                SecurityExchangeHours.AlwaysOpen(TimeZones.NewYork),
                new Cash("USD", 0, 0),
                SymbolProperties.GetDefault("USD"),
                ErrorCurrencyConverter.Instance,
                RegisteredSecurityDataTypesProvider.Null,
                new SecurityCache());

            Assert.AreEqual(expectedLeverage, brokerageModel.GetLeverage(security));
        }

        [Test]
        public void CanSubmitCfdOrder()
        {
            var security = new Cfd(Symbols.DE10YBEUR,
                SecurityExchangeHours.AlwaysOpen(TimeZones.NewYork),
                new Cash("USD", 0, 0),
                SymbolProperties.GetDefault("USD"),
                ErrorCurrencyConverter.Instance,
                RegisteredSecurityDataTypesProvider.Null,
                new SecurityCache());
            var order = new MarketOrder(security.Symbol, 1, new DateTime(2023, 1, 20));

            var canSubmit = _interactiveBrokersBrokerageModel.CanSubmitOrder(security, order, out _);

            Assert.IsTrue(canSubmit);
        }

        private static List<Security> GetUnsupportedOptions()
        {
            // Index option
            var spxSymbol = Symbol.Create("SPX", SecurityType.IndexOption, Market.USA);
            var spx = new Security(
                SecurityExchangeHours.AlwaysOpen(TimeZones.Utc),
                new SubscriptionDataConfig(typeof(TradeBar), spxSymbol, Resolution.Minute, TimeZones.Utc, TimeZones.Utc, false, true, false),
                new Cash("USD", 1000, 1),
                SymbolProperties.GetDefault(Currencies.USD),
                ErrorCurrencyConverter.Instance,
                RegisteredSecurityDataTypesProvider.Null,
                new SecurityCache());

            //Cash settled option
            var vixSymbol = Symbol.Create("VIX", SecurityType.Option, Market.USA);
            var vix = new Option(
                SecurityExchangeHours.AlwaysOpen(TimeZones.Utc),
                new SubscriptionDataConfig(typeof(TradeBar), vixSymbol, Resolution.Minute, TimeZones.Utc, TimeZones.Utc, false, true, false),
                new Cash("USD", 1000, 1),
                new OptionSymbolProperties(SymbolProperties.GetDefault(Currencies.USD)),
                ErrorCurrencyConverter.Instance,
                RegisteredSecurityDataTypesProvider.Null);
            vix.ExerciseSettlement = SettlementType.Cash;

            return new() {spx, vix};
        }

        private static TestCaseData[] GetForexOrderTestCases()
        {
            return new[]
            {
                Tuple.Create("USDCAD", 25000m, 7000000m),
                Tuple.Create("AUDUSD", 25000m, 6000000m),
                Tuple.Create("CADUSD", 25000m, 6000000m),
                Tuple.Create("CHFUSD", 25000m, 6000000m),
                Tuple.Create("CNHUSD", 150000m, 40000000m),
                Tuple.Create("CZKUSD", 0m, 0m), // need market price in USD or EUR -- do later when we support
                Tuple.Create("DKKUSD", 150000m, 35000000m),
                Tuple.Create("EURUSD", 20000m, 6000000m),
                Tuple.Create("GBPUSD", 20000m, 5000000m),
                Tuple.Create("HKDUSD", 200000m, 50000000m),
                Tuple.Create("HUFUSD", 0m, 0m), // need market price in USD or EUR -- do later when we support
                Tuple.Create("ILSUSD", 0m, 0m), // need market price in USD or EUR -- do later when we support
                Tuple.Create("KRWUSD", 0m, 200000000m),
                Tuple.Create("JPYUSD", 2500000m, 550000000m),
                Tuple.Create("MXNUSD", 300000m, 70000000m),
                Tuple.Create("NOKUSD", 150000m, 35000000m),
                Tuple.Create("NZDUSD", 35000m, 8000000m),
                Tuple.Create("PLNUSD", 0m, 0m), // need market price in USD or EUR -- do later when we support
                Tuple.Create("RUBUSD", 750000m, 30000000m),
                Tuple.Create("SEKUSD", 175000m, 40000000m),
                Tuple.Create("SGDUSD", 35000m, 8000000m),
                Tuple.Create("ZARUSD", 350000m, 100000000m),
                Tuple.Create("INRUSD", 0m, 0m) // not in the limits dictionary, should always return false
            }
            .Select(x =>
            {
                var currencyPair = x.Item1;
                Forex.DecomposeCurrencyPair(currencyPair, out var baseCurrency, out var quoteCurrency);
                var forexSymbol = Symbol.Create(currencyPair, SecurityType.Forex, Market.USA);
                var forex = new Forex(
                    forexSymbol,
                    SecurityExchangeHours.AlwaysOpen(TimeZones.Utc),
                    new Cash(quoteCurrency, 0, 0.7m),
                    new Cash(baseCurrency, 0, 1),
                    SymbolProperties.GetDefault(quoteCurrency),
                    ErrorCurrencyConverter.Instance,
                    RegisteredSecurityDataTypesProvider.Null,
                    new ForexCache());

                var min = x.Item2;
                var max = x.Item3;

                if (min != 0m || max != 0)
                {
                    if (min == 0m)
                    {
                        return new[]
                        {
                            // buy
                            new TestCaseData(forex, min, false),
                            new TestCaseData(forex, max * 1.001m, false),
                            new TestCaseData(forex, 0.001m, true),
                            new TestCaseData(forex, max, true),
                            new TestCaseData(forex, max / 2, true),
                            // sell
                            new TestCaseData(forex, -max * 1.001m, false),
                            new TestCaseData(forex, -0.001m, true),
                            new TestCaseData(forex, -max, true),
                            new TestCaseData(forex, -max / 2, true)
                        };
                    }

                    return new[]
                    {
                        // buy
                        new TestCaseData(forex, min * 0.999m, false),
                        new TestCaseData(forex, max * 1.001m, false),
                        new TestCaseData(forex, min, true),
                        new TestCaseData(forex, max, true),
                        new TestCaseData(forex, (min + max) / 2, true),
                        // sell
                        new TestCaseData(forex, -min * 0.999m, false),
                        new TestCaseData(forex, -max * 1.001m, false),
                        new TestCaseData(forex, -min, true),
                        new TestCaseData(forex, -max, true),
                        new TestCaseData(forex, -(min + max) / 2, true)
                    };
                }

                // min and max are 0, need market price in USD or EUR, we don't support it yet
                return new[] { new TestCaseData(forex, 100000m, false) };
            })
            .SelectMany(x => x)
            .ToArray();
        }
    }
}
