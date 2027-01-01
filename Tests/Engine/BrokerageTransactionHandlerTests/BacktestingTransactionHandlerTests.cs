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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Moq;
using NUnit.Framework;
using QuantConnect.Brokerages;
using QuantConnect.Brokerages.Backtesting;
using QuantConnect.Brokerages.Paper;
using QuantConnect.Data.Market;
using QuantConnect.Lean.Engine.Results;
using QuantConnect.Lean.Engine.TransactionHandlers;
using QuantConnect.Logging;
using QuantConnect.Orders;
using QuantConnect.Orders.Fees;
using QuantConnect.Orders.Fills;
using QuantConnect.Packets;
using QuantConnect.Securities;
using QuantConnect.Tests.Engine.DataFeeds;

namespace QuantConnect.Tests.Engine.BrokerageTransactionHandlerTests
{
    [TestFixture]
    public class BacktestingTransactionHandlerTests
    {
        private const string Ticker = "EURUSD";
        private BrokerageTransactionHandlerTests.TestAlgorithm _algorithm;

        [SetUp]
        public void Initialize()
        {
            _algorithm = new BrokerageTransactionHandlerTests.TestAlgorithm
            {
                HistoryProvider = new BrokerageTransactionHandlerTests.EmptyHistoryProvider()
            };
            _algorithm.SubscriptionManager.SetDataManager(new DataManagerStub(_algorithm));
            _algorithm.SetBrokerageModel(BrokerageName.FxcmBrokerage);
            _algorithm.SetCash(100000);
            _algorithm.AddSecurity(SecurityType.Forex, Ticker);
            _algorithm.SetFinishedWarmingUp();
            TestPartialFilledModel.FilledOrders = new Dictionary<int, Order>();
        }

        [Test]
        public void InvalidOrderRequestWontSetTicketAsProcessed()
        {
            //Initializes the transaction handler
            var transactionHandler = new BacktestingTransactionHandler();
            using var backtestingBrokerage = new BacktestingBrokerage(_algorithm);
            transactionHandler.Initialize(_algorithm, backtestingBrokerage, new BacktestingResultHandler());

            try
            {
                // Creates the order
                var security = _algorithm.Securities[Ticker];
                var orderRequest = new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, 600, 0, 0, 0, DateTime.Now, "");

                // Mock the order processor
                var orderProcessorMock = new Mock<IOrderProcessor>();
                orderProcessorMock.Setup(m => m.GetOrderTicket(It.IsAny<int>())).Returns(new OrderTicket(_algorithm.Transactions, orderRequest));
                _algorithm.Transactions.SetOrderProcessor(orderProcessorMock.Object);

                transactionHandler.AddOrder(orderRequest);

                transactionHandler.AddOrder(orderRequest);

                // 600 after round off becomes 0 -> order is not placed
                Assert.IsTrue(orderRequest.Response.IsProcessed);
                Assert.IsTrue(orderRequest.Response.IsError);
                Assert.IsTrue(orderRequest.Response.ErrorMessage
                    .Contains("Cannot process submit request because order with id {0} already exists"));
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        [Test]
        public void SendingNewOrderFromOnOrderEvent()
        {
            //Initializes the transaction handler
            var transactionHandler = new BacktestingTransactionHandler();
            using var brokerage = new BacktestingBrokerage(_algorithm);
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());

            try
            {
                // Creates a market order
                var security = _algorithm.Securities[Ticker];
                var price = 1.12m;
                // Use a recent price so the data is not stale relative to the order submission time, otherwise the
                // market orders would wait for fresh data instead of filling.
                var reference = new DateTime(2026, 06, 26, 12, 0, 0);
                security.SetMarketPrice(new Tick(reference.AddMinutes(-1), security.Symbol, price, price, price));
                var orderRequest = new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, 1000, 0, 0, 0, reference, "");
                var orderRequest2 = new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, -1000, 0, 0, 0, reference, "");
                orderRequest.SetOrderId(1);
                orderRequest2.SetOrderId(2);

                // Mock the order processor
                var orderProcessorMock = new Mock<IOrderProcessor>();
                orderProcessorMock.Setup(m => m.GetOrderTicket(It.Is<int>(i => i == 1))).Returns(new OrderTicket(_algorithm.Transactions, orderRequest));
                orderProcessorMock.Setup(m => m.GetOrderTicket(It.Is<int>(i => i == 2))).Returns(new OrderTicket(_algorithm.Transactions, orderRequest2));
                _algorithm.Transactions.SetOrderProcessor(orderProcessorMock.Object);

                var orderEventCalls = 0;
                brokerage.OrdersStatusChanged += (sender, orderEvents) =>
                {
                    orderEventCalls++;
                    var orderEvent = orderEvents[0];
                    switch (orderEventCalls)
                    {
                        case 1:
                            Assert.AreEqual(1, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Submitted, orderEvent.Status);

                            // we send a new order request
                            transactionHandler.Process(orderRequest2);
                            break;
                        case 2:
                            Assert.AreEqual(2, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Submitted, orderEvent.Status);
                            break;
                        case 3:
                            Assert.AreEqual(1, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Filled, orderEvent.Status);
                            break;
                        case 4:
                            Assert.AreEqual(2, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Filled, orderEvent.Status);
                            break;
                    }
                    Log.Trace($"{orderEvent}");
                };

                transactionHandler.Process(orderRequest);

                Assert.IsTrue(orderRequest.Response.IsProcessed);
                Assert.IsTrue(orderRequest.Response.IsSuccess);
                Assert.AreEqual(OrderRequestStatus.Processed, orderRequest.Status);
                Assert.IsTrue(orderRequest2.Response.IsProcessed);
                Assert.IsTrue(orderRequest2.Response.IsSuccess);
                Assert.AreEqual(OrderRequestStatus.Processed, orderRequest2.Status);

                var order1 = transactionHandler.GetOrderById(1);
                Assert.AreEqual(OrderStatus.Filled, order1.Status);
                var order2 = transactionHandler.GetOrderById(2);
                Assert.AreEqual(OrderStatus.Filled, order2.Status);

                // 2 submitted and 2 filled
                Assert.AreEqual(4, orderEventCalls);
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        [Test]
        public void SendingNewOrderFromPartiallyFilledOnOrderEvent()
        {
            //Initializes the transaction handler
            var transactionHandler = new BacktestingTransactionHandler();
            using var brokerage = new BacktestingBrokerage(_algorithm);
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());

            try
            {
                // Creates a market order
                var security = _algorithm.Securities[Ticker];
                security.FillModel = new TestPartialFilledModel();

                var price = 1.12m;
                security.SetMarketPrice(new Tick(DateTime.UtcNow.AddDays(-1), security.Symbol, price, price, price));
                var orderRequest = new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, 2000, 0, 0, 9, DateTime.UtcNow, "");
                var orderRequest2 = new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, -2000, 0, 0, 9, DateTime.UtcNow, "");
                orderRequest.SetOrderId(1);
                orderRequest2.SetOrderId(2);

                // Mock the order processor
                var orderProcessorMock = new Mock<IOrderProcessor>();
                orderProcessorMock.Setup(m => m.GetOrderTicket(It.Is<int>(i => i == 1))).Returns(new OrderTicket(_algorithm.Transactions, orderRequest));
                orderProcessorMock.Setup(m => m.GetOrderTicket(It.Is<int>(i => i == 2))).Returns(new OrderTicket(_algorithm.Transactions, orderRequest2));
                _algorithm.Transactions.SetOrderProcessor(orderProcessorMock.Object);

                var orderEventCalls = 0;
                brokerage.OrdersStatusChanged += (sender, orderEvents) =>
                {
                    orderEventCalls++;
                    var orderEvent = orderEvents[0];
                    switch (orderEventCalls)
                    {
                        case 1:
                            Assert.AreEqual(1, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Submitted, orderEvent.Status);

                            // we send a new order request
                            transactionHandler.Process(orderRequest2);
                            break;
                        case 2:
                            Assert.AreEqual(2, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Submitted, orderEvent.Status);
                            break;
                        case 3:
                            Assert.AreEqual(1, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.PartiallyFilled, orderEvent.Status);
                            break;
                        case 4:
                            Assert.AreEqual(2, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.PartiallyFilled, orderEvent.Status);
                            break;
                        case 5:
                            Assert.AreEqual(1, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Filled, orderEvent.Status);
                            break;
                        case 6:
                            Assert.AreEqual(2, orderEvent.OrderId);
                            Assert.AreEqual(OrderStatus.Filled, orderEvent.Status);
                            break;
                    }
                    Log.Trace($"{orderEvent}");
                };

                transactionHandler.Process(orderRequest);

                Assert.IsTrue(orderRequest.Response.IsProcessed);
                Assert.IsTrue(orderRequest.Response.IsSuccess);
                Assert.AreEqual(OrderRequestStatus.Processed, orderRequest.Status);
                Assert.IsTrue(orderRequest2.Response.IsProcessed);
                Assert.IsTrue(orderRequest2.Response.IsSuccess);
                Assert.AreEqual(OrderRequestStatus.Processed, orderRequest2.Status);

                var order1 = transactionHandler.GetOrderById(1);
                Assert.AreEqual(OrderStatus.Filled, order1.Status);
                var order2 = transactionHandler.GetOrderById(2);
                Assert.AreEqual(OrderStatus.Filled, order2.Status);

                // 2 submitted and 2 PartiallyFilled and 2 Filled
                Assert.AreEqual(6, orderEventCalls);
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        // the bid is 99.9 and the ask 100.1. Unlike a plain limit order, an immediate one is over at the moment it's sent
        [TestCase("ImmediateOrCancel", 100.1, 10, OrderStatus.Filled, 10)]
        [TestCase("FillOrKill", 100.1, 10, OrderStatus.Filled, 10)]
        [TestCase("ImmediateOrCancel", 100, 10, OrderStatus.Canceled, 0)]
        [TestCase("FillOrKill", 100, 10, OrderStatus.Canceled, 0)]
        // a fill model with 4 available
        [TestCase("ImmediateOrCancel", 100.1, 4, OrderStatus.Canceled, 4)]
        [TestCase("FillOrKill", 100.1, 4, OrderStatus.Canceled, 0)]
        [TestCase("Day", 105, 10, OrderStatus.Submitted, 0)]
        public void ImmediateOrdersAreDoneAtTheMomentTheyAreSent(string timeInForce, decimal limitPrice, int available, OrderStatus expectedStatus, int expectedQuantity)
        {
            var transactionHandler = new BacktestingTransactionHandler();
            using var brokerage = new BacktestingBrokerage(_algorithm);
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());
            _algorithm.Transactions.SetOrderProcessor(transactionHandler);

            try
            {
                _algorithm.SetBrokerageModel(BrokerageName.InteractiveBrokersBrokerage);
                var time = new DateTime(2026, 12, 18, 11, 0, 0);
                _algorithm.SetDateTime(time.ConvertToUtc(TimeZones.NewYork));
                var security = _algorithm.AddEquity("SPY");
                security.FillModel = new LimitedMarketFillModel { Available = available };
                security.SetMarketPrice(new TradeBar(time.AddMinutes(-1), security.Symbol, 100, 100, 100, 100, 100, Time.OneMinute));
                security.SetMarketPrice(new QuoteBar(time.AddMinutes(-1), security.Symbol, new Bar(99.9m, 99.9m, 99.9m, 99.9m), 1, new Bar(100.1m, 100.1m, 100.1m, 100.1m), 1, Time.OneMinute));

                var events = new List<OrderEvent>();
                brokerage.OrdersStatusChanged += (_, orderEvents) => events.AddRange(orderEvents);

                var ticket = _algorithm.LimitOrder(security.Symbol, 10, limitPrice, orderProperties: new InteractiveBrokersOrderProperties
                {
                    TimeInForce = timeInForce switch { "Day" => TimeInForce.Day, "FillOrKill" => TimeInForce.FillOrKill, _ => TimeInForce.ImmediateOrCancel }
                });
                // the end of the time step, and another one without new data
                brokerage.Scan();
                brokerage.Scan();

                Assert.AreEqual(expectedStatus, ticket.Status, ticket.SubmitRequest.Response.ErrorMessage);
                Assert.AreEqual(expectedQuantity, ticket.QuantityFilled);
                Assert.AreEqual(expectedQuantity, security.Holdings.Quantity);
                Assert.AreEqual(expectedStatus, events.Last().Status);
                Assert.AreEqual(expectedStatus == OrderStatus.Submitted ? 1 : 0, transactionHandler.GetOpenOrders().Count);
                Assert.AreEqual(1 + (expectedQuantity != 0 ? 1 : 0) + (expectedStatus == OrderStatus.Canceled ? 1 : 0), events.Count);
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        private class LimitedMarketFillModel : EquityFillModel
        {
            public int Available { get; init; }

            public override OrderEvent MarketFill(Security asset, MarketOrder order)
            {
                var fill = base.MarketFill(asset, order);
                if (Available < order.Quantity)
                {
                    fill.FillQuantity = Available;
                    fill.Status = OrderStatus.PartiallyFilled;
                }
                return fill;
            }
        }

        [Test]
        public void MarketIfTouchedWaitsForItsPrice()
        {
            var transactionHandler = new BacktestingTransactionHandler();
            using var brokerage = new BacktestingBrokerage(_algorithm);
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());
            _algorithm.Transactions.SetOrderProcessor(transactionHandler);

            try
            {
                _algorithm.SetBrokerageModel(BrokerageName.InteractiveBrokersBrokerage);
                var time = new DateTime(2026, 12, 18, 11, 0, 0);
                _algorithm.SetDateTime(time.ConvertToUtc(TimeZones.NewYork));
                var security = _algorithm.AddEquity("SPY");
                security.SetMarketPrice(new TradeBar(time.AddMinutes(-1), security.Symbol, 100, 100, 100, 100, 100, Time.OneMinute));

                void NextBar(decimal open, decimal low)
                {
                    security.SetMarketPrice(new TradeBar(time, security.Symbol, open, open, low, low, 100, Time.OneMinute));
                    time = time.AddMinutes(1);
                    _algorithm.SetDateTime(time.ConvertToUtc(TimeZones.NewYork));
                    transactionHandler.ProcessSynchronousEvents();
                    transactionHandler.ProcessSynchronousEvents();
                }

                var ticket = _algorithm.StopMarketOrder(security.Symbol, 10, 95, orderProperties: new InteractiveBrokersOrderProperties { MarketIfTouched = true });
                var stopTicket = _algorithm.StopMarketOrder(security.Symbol, 10, 95, orderProperties: new InteractiveBrokersOrderProperties());

                // a stop order to buy is already triggered above its price
                NextBar(100, 96);
                Assert.AreEqual(OrderStatus.Filled, stopTicket.Status);
                Assert.AreEqual(OrderStatus.Submitted, ticket.Status, ticket.SubmitRequest.Response.ErrorMessage);

                // the new trigger price can't be touched by the bar which came before it
                Assert.IsTrue(ticket.UpdateStopPrice(97).IsSuccess);
                transactionHandler.ProcessSynchronousEvents();
                Assert.AreEqual(OrderStatus.UpdateSubmitted, ticket.Status);

                NextBar(98, 96.5m);
                Assert.AreEqual(OrderStatus.Filled, ticket.Status);
                Assert.AreEqual(97m, ticket.AverageFillPrice);
                Assert.AreEqual(10, ticket.QuantityFilled);
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        [Test]
        public void TrailingStopLimitStaysTriggeredAfterAnUpdate()
        {
            var transactionHandler = new BacktestingTransactionHandler();
            using var brokerage = new BacktestingBrokerage(_algorithm);
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());
            _algorithm.Transactions.SetOrderProcessor(transactionHandler);

            try
            {
                _algorithm.SetBrokerageModel(BrokerageName.InteractiveBrokersBrokerage);
                var time = new DateTime(2026, 12, 18, 11, 0, 0);
                _algorithm.SetDateTime(time.ConvertToUtc(TimeZones.NewYork));
                var security = _algorithm.AddEquity("SPY");
                security.SetMarketPrice(new TradeBar(time.AddMinutes(-1), security.Symbol, 100, 100, 100, 100, 100, Time.OneMinute));

                void NextBar(decimal high, decimal low, decimal close)
                {
                    security.SetMarketPrice(new TradeBar(time, security.Symbol, close, high, low, close, 100, Time.OneMinute));
                    time = time.AddMinutes(1);
                    _algorithm.SetDateTime(time.ConvertToUtc(TimeZones.NewYork));
                    // before and after the algorithm gets the data
                    transactionHandler.ProcessSynchronousEvents();
                    transactionHandler.ProcessSynchronousEvents();
                }

                var ticket = _algorithm.TrailingStopOrder(security.Symbol, -10, 5, false,
                    orderProperties: new InteractiveBrokersOrderProperties { TrailingStopLimitOffset = 0.5m });
                TrailingStopOrder GetOrder() => (TrailingStopOrder)transactionHandler.GetOrderById(ticket.OrderId);
                Assert.AreEqual(95m, GetOrder().StopPrice, ticket.SubmitRequest.Response.ErrorMessage);

                // the low can be from before the stop moved above it
                NextBar(102, 96, 101);
                Assert.AreEqual(97m, GetOrder().StopPrice);
                Assert.IsFalse(GetOrder().StopTriggered);

                // through the limit of 96.5 too
                NextBar(98, 90, 91);
                Assert.IsTrue(GetOrder().StopTriggered);
                Assert.AreEqual(time.ConvertToUtc(TimeZones.NewYork), GetOrder().StopTriggeredTime);
                Assert.AreEqual(OrderStatus.Submitted, ticket.Status);

                // the brokerage gets a new copy of the order: it must not start trailing again
                Assert.IsTrue(ticket.UpdateQuantity(-5).IsSuccess);
                NextBar(92, 90, 91);
                Assert.AreEqual(-5, GetOrder().Quantity);
                Assert.IsTrue(GetOrder().StopTriggered);
                Assert.AreEqual(97m, GetOrder().StopPrice);

                NextBar(99, 91, 98);
                Assert.AreEqual(OrderStatus.Filled, ticket.Status);
                Assert.AreEqual(-5, ticket.QuantityFilled);
                Assert.AreEqual(98m, ticket.AverageFillPrice);
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        [Test]
        public void ProcessesOrdersInLivePaperTrading()
        {
            //Initializes the transaction handler
            var transactionHandler = new BacktestingTransactionHandler();
            using var brokerage = new PaperBrokerage(_algorithm, null);
            _algorithm.SetLiveMode(true);
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());

            try
            {
                // Creates a market order
                var security = _algorithm.Securities[Ticker];
                var price = 1.12m;
                security.SetMarketPrice(new Tick(DateTime.UtcNow.AddDays(-1), security.Symbol, price, price, price));
                var reference = new DateTime(2025, 07, 03, 10, 0, 0);
                var orderRequest = new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, 1000, 0, 0, 0, reference, "");
                var orderRequest2 = new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, -1000, 0, 0, 0, reference.AddSeconds(1), "");
                orderRequest.SetOrderId(1);
                orderRequest2.SetOrderId(2);

                // Mock the order processor
                var orderProcessorMock = new Mock<IOrderProcessor>();
                orderProcessorMock.Setup(m => m.GetOrderTicket(It.Is<int>(i => i == 1))).Returns(new OrderTicket(_algorithm.Transactions, orderRequest));
                orderProcessorMock.Setup(m => m.GetOrderTicket(It.Is<int>(i => i == 2))).Returns(new OrderTicket(_algorithm.Transactions, orderRequest2));
                _algorithm.Transactions.SetOrderProcessor(orderProcessorMock.Object);

                var allOrderEvents = new List<OrderEvent>();
                using var eventsReceived = new AutoResetEvent(false);

                brokerage.OrdersStatusChanged += (sender, orderEvents) =>
                {
                    var orderEvent = orderEvents[0];
                    lock (allOrderEvents)
                    {
                        allOrderEvents.Add(orderEvent);
                        if (allOrderEvents.Count == 4)
                        {
                            eventsReceived.Set();
                        }
                    }

                    // Let's place another order before this one is filled
                    if (orderEvent.OrderId == 1 && orderEvent.Status == OrderStatus.Submitted)
                    {
                        transactionHandler.Process(orderRequest2);
                    }

                    Log.Debug($"{orderEvent}");
                };

                transactionHandler.Process(orderRequest);

                if (!eventsReceived.WaitOne(10000))
                {
                    Assert.Fail($"Did not receive all order events, received {allOrderEvents.Count} order events: {string.Join(", ", allOrderEvents)}");
                }

                Assert.IsTrue(orderRequest.Response.IsProcessed);
                Assert.IsTrue(orderRequest.Response.IsSuccess);
                Assert.AreEqual(OrderRequestStatus.Processed, orderRequest.Status);

                Assert.IsTrue(orderRequest2.Response.IsProcessed);
                Assert.IsTrue(orderRequest2.Response.IsSuccess);
                Assert.AreEqual(OrderRequestStatus.Processed, orderRequest2.Status);

                var order1 = transactionHandler.GetOrderById(1);
                Assert.AreEqual(OrderStatus.Filled, order1.Status);

                var order2 = transactionHandler.GetOrderById(2);
                Assert.AreEqual(OrderStatus.Filled, order2.Status);

                // 2 submitted and 2 filled
                Assert.AreEqual(4, allOrderEvents.Count);

                var firstOrderSubmittedEvent = allOrderEvents.FirstOrDefault(x => x.OrderId == 1 && x.Status == OrderStatus.Submitted);
                Assert.IsNotNull(firstOrderSubmittedEvent);
                var firstOrderFilledEvent = allOrderEvents.FirstOrDefault(x => x.OrderId == 1 && x.Status == OrderStatus.Filled);
                Assert.IsNotNull(firstOrderFilledEvent);

                var secondOrderSubmittedEvent = allOrderEvents.FirstOrDefault(x => x.OrderId == 2 && x.Status == OrderStatus.Submitted);
                Assert.IsNotNull(secondOrderSubmittedEvent);
                var secondOrderFilledEvent = allOrderEvents.FirstOrDefault(x => x.OrderId == 2 && x.Status == OrderStatus.Filled);
                Assert.IsNotNull(secondOrderFilledEvent);
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        [Test]
        public void ProcessesOrdersConcurrentlyInLivePaperTrading()
        {
            _algorithm.SetLiveMode(true);
            using var brokerage = new PaperBrokerage(_algorithm, null);

            const int expectedOrdersCount = 20;
            using var finishedEvent = new ManualResetEventSlim(false);
            var transactionHandler = new TestablePaperBrokerageTransactionHandler(expectedOrdersCount, finishedEvent);
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());
            
            try
            {
                _algorithm.Transactions.SetOrderProcessor(transactionHandler);

                var security = (Security)_algorithm.AddEquity("SPY");
                _algorithm.SetFinishedWarmingUp();

                // Set up security
                var reference = new DateTime(2025, 07, 03, 10, 0, 0);
                security.SetMarketPrice(new Tick(reference, security.Symbol, 300, 300));

                // Creates the order
                var orderRequests = Enumerable.Range(0, expectedOrdersCount)
                    .Select(_ => new SubmitOrderRequest(OrderType.Market, security.Type, security.Symbol, 1000, 0, 0, 0, reference, ""))
                    .ToList();

                // Act
                for (var i = 0; i < orderRequests.Count; i++)
                {
                    var orderRequest = orderRequests[i];
                    orderRequest.SetOrderId(i + 1);
                    transactionHandler.Process(orderRequest);
                }

                // Wait for all orders to be processed
                Assert.IsTrue(finishedEvent.Wait(10000));
                Assert.Greater(transactionHandler.ProcessingThreadNames.Count, 1);
                CollectionAssert.AreEquivalent(orderRequests.Select(x => x.ToString()), transactionHandler.ProcessedRequests.Select(x => x.ToString()));
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        [Test]
        public void ProcessesContingentOrdersInLivePaperTrading()
        {
            // the fxcm brokerage model doesn't support contingent orders
            _algorithm.SetBrokerageModel(BrokerageName.Default);
            _algorithm.SetLiveMode(true);
            using var brokerage = new PaperBrokerage(_algorithm, new LiveNodePacket());
            var transactionHandler = new BacktestingTransactionHandler();
            transactionHandler.Initialize(_algorithm, brokerage, new BacktestingResultHandler());

            try
            {
                _algorithm.Transactions.SetOrderProcessor(transactionHandler);
                var security = _algorithm.Securities[Ticker];
                _algorithm.Portfolio.CashBook["EUR"].ConversionRate = 1.1m;
                var time = new DateTime(2025, 07, 03, 10, 0, 0);
                void Step(decimal price)
                {
                    time = time.AddMinutes(1);
                    _algorithm.SetDateTime(time);
                    security.SetMarketPrice(new Tick(time, security.Symbol, price, price, price));
                    // like the live engine on each time loop, scans the paper brokerage
                    transactionHandler.ProcessSynchronousEvents();
                }
                Step(1.10m);

                var tickets = _algorithm.BracketOrder(security.Symbol, 1000, takeProfitPrice: 1.12m, stopLossPrice: 1.05m, limitPrice: 1.09m);
                var entry = tickets[0];
                Assert.AreEqual(3, tickets.Count, tickets[0].SubmitRequest.Response.ErrorMessage);
                var takeProfit = tickets[1];
                var stopLoss = tickets[2];

                // the transaction threads place the set once all its orders arrived
                Assert.IsTrue(SpinWait.SpinUntil(() => tickets.All(x => x.Status == OrderStatus.Submitted), 10000),
                    $"The contingent orders were not submitted: {string.Join(", ", tickets.Select(x => x.Status))}");
                Assert.IsTrue(takeProfit.Contingency.IsWaitingForTrigger);
                Assert.IsTrue(stopLoss.Contingency.IsWaitingForTrigger);

                // the children are held even if the price goes through their prices
                Step(1.13m);
                Assert.IsTrue(tickets.All(x => x.Status == OrderStatus.Submitted));

                // the entry fills, triggering the children
                Step(1.08m);
                Assert.AreEqual(OrderStatus.Filled, entry.Status);
                Assert.IsTrue(new[] { takeProfit, stopLoss }.All(x => x.Status == OrderStatus.Submitted && !x.Contingency.IsWaitingForTrigger));
                Assert.AreEqual(1000, security.Holdings.Quantity);

                // the take profit fills, canceling the stop loss
                Step(1.13m);
                Assert.AreEqual(OrderStatus.Filled, takeProfit.Status);
                Assert.AreEqual(OrderStatus.Canceled, stopLoss.Status);
                Assert.AreEqual(0, security.Holdings.Quantity);
                Assert.IsEmpty(_algorithm.Transactions.GetOpenOrders());
            }
            finally
            {
                transactionHandler.Exit();
            }
        }

        private class TestablePaperBrokerageTransactionHandler : BacktestingTransactionHandler
        {
            private readonly int _expectedOrdersCount;
            private readonly ManualResetEventSlim _finishedEvent;
            private int _currentOrdersCount;

            public HashSet<string> ProcessingThreadNames = new();

            public ConcurrentBag<OrderRequest> ProcessedRequests = new();

            public TestablePaperBrokerageTransactionHandler(int expectedOrdersCount, ManualResetEventSlim finishedEvent)
            {
                _expectedOrdersCount = expectedOrdersCount;
                _finishedEvent = finishedEvent;
            }

            public override void HandleOrderRequest(OrderRequest request)
            {
                base.HandleOrderRequest(request);

                // Capture the thread name for debugging purposes
                lock (ProcessingThreadNames)
                {
                    ProcessingThreadNames.Add(Thread.CurrentThread.Name ?? Environment.CurrentManagedThreadId.ToStringInvariant());
                }

                ProcessedRequests.Add(request);

                if (Interlocked.Increment(ref _currentOrdersCount) >= _expectedOrdersCount)
                {
                    // Signal that we have processed the expected number of orders
                    _finishedEvent.Set();
                }
            }
        }

        internal class TestPartialFilledModel : IFillModel
        {
            public static Dictionary<int, Order> FilledOrders;

            public Fill Fill(FillModelParameters parameters)
            {
                var order = parameters.Order;
                var status = OrderStatus.PartiallyFilled;
                if (FilledOrders.ContainsKey(order.Id))
                {
                    status = OrderStatus.Filled;
                }
                FilledOrders[order.Id] = order;
                return new Fill(new OrderEvent(order, DateTime.UtcNow, OrderFee.Zero)
                {
                    FillPrice = parameters.Security.Price,
                    FillQuantity = order.Quantity / 2,
                    Status = status
                });
            }
        }
    }
}
