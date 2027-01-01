using System;
using System.Collections.Generic;

namespace Skua.Core.Utils
{
    public static class StringUtils
    {
        public static string Join(this string[] items, char separator)
        {
            if (items == null)
                throw new ArgumentNullException(nameof(items));

            return string.Join(separator.ToString(), items);
        }

        public static string Join(this IEnumerable<string> items, char separator)
        {
            if (items == null)
                throw new ArgumentNullException(nameof(items));

            return string.Join(separator.ToString(), items);
        }

        public static string Join(this string[] items, string separator)
        {
            if (items == null)
                throw new ArgumentNullException(nameof(items));

            return string.Join(separator, items);
        }

        public static string Join(this IEnumerable<string> items, string separator)
        {
            if (items == null)
                throw new ArgumentNullException(nameof(items));

            return string.Join(separator, items);
        }
    }
}
