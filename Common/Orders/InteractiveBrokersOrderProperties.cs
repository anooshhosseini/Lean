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

using System.Collections.Generic;
using QuantConnect.Interfaces;

namespace QuantConnect.Orders
{
    /// <summary>
    /// Contains additional properties and settings for an order submitted to Interactive Brokers
    /// </summary>
    public class InteractiveBrokersOrderProperties : OrderProperties
    {
        /// <summary>
        /// The linked account for which to submit the order (only used by Financial Advisors)
        /// </summary>
        /// <remarks>Mutually exclusive with FaProfile and FaGroup</remarks>
        public string Account { get; set; }

        /// <summary>
        /// The account group for the order (only used by Financial Advisors)
        /// </summary>
        /// <remarks>Mutually exclusive with FaProfile and Account</remarks>
        public string FaGroup { get; set; }

        /// <summary>
        /// The allocation method for the account group order (only used by Financial Advisors)
        /// Supported allocation methods are: Equal, NetLiq, AvailableEquity, PctChange
        /// </summary>
        public string FaMethod { get; set; }

        /// <summary>
        /// The percentage for the percent change method (only used by Financial Advisors)
        /// </summary>
        public int FaPercentage { get; set; }

        /// <summary>
        /// The allocation profile to be used for the order (only used by Financial Advisors)
        /// </summary>
        /// <remarks>Mutually exclusive with FaGroup and Account</remarks>
        public string FaProfile { get; set; }

        /// <summary>
        /// If set to true, allows orders to also trigger or fill outside of regular trading hours.
        /// </summary>
        public bool OutsideRegularTradingHours { get; set; }

        /// <summary>
        /// The IB algo which works the order, e.g. Adaptive, Vwap, Twap, ArrivalPx, PctVol, DarkIce, ClosePx. Null or empty for none
        /// </summary>
        /// <remarks>
        /// Only for market and limit orders with a <see cref="TimeInForce.Day"/> time in force. The algo runs at IB: backtesting fills
        /// the order like any other market or limit order.
        /// </remarks>
        public string AlgoStrategy { get; set; }

        /// <summary>
        /// The parameters of the <see cref="AlgoStrategy"/> by name, as IB documents them, e.g. adaptivePriority: Urgent, Normal or Patient
        /// </summary>
        public Dictionary<string, string> AlgoParameters { get; set; }

        /// <summary>
        /// Set to true to send a limit order as an IB MidPrice order: it follows the midpoint of the bid and the ask,
        /// and its limit price is the cap, the worst price it accepts
        /// </summary>
        /// <remarks>
        /// Only for US equities during regular trading hours, with a <see cref="TimeInForce.Day"/> or <see cref="TimeInForce.GoodTilCanceled"/>
        /// time in force. The order only fills if someone trades at the midpoint, so it can stay open.
        /// </remarks>
        public bool MidPrice { get; set; }

        /// <summary>
        /// Set it to send a trailing stop order as an IB trailing stop limit order: once the stop is reached it becomes a limit order, instead of a
        /// market one, with the limit price this far below the stop price for a sell, above it for a buy. Null for a normal trailing stop order
        /// </summary>
        /// <remarks>
        /// Only for US equities during regular trading hours, with a trailing amount which isn't a percentage. If the price moves through
        /// the limit price too, the order can stay open without filling: a larger offset makes that less likely, at a worse price.
        /// </remarks>
        public decimal? TrailingStopLimitOffset { get; set; }

        /// <summary>
        /// Set to true to send a stop market order as an IB market if touched order. Its stop price is the trigger price, but on the other side of
        /// the market: a buy triggers when the price falls to it, and a sell when the price rises to it. Then it's a market order
        /// </summary>
        /// <remarks>
        /// Only for US equities during regular trading hours, with a <see cref="TimeInForce.Day"/> or <see cref="TimeInForce.GoodTilCanceled"/>
        /// time in force, and not as part of contingent orders. The trigger price doesn't limit the price of the fill.
        /// </remarks>
        public bool MarketIfTouched { get; set; }

        /// <summary>
        /// Returns a new instance clone of this object
        /// </summary>
        public override IOrderProperties Clone()
        {
            var clone = (InteractiveBrokersOrderProperties)MemberwiseClone();
            if (AlgoParameters != null)
            {
                clone.AlgoParameters = new Dictionary<string, string>(AlgoParameters);
            }
            return clone;
        }
    }
}
