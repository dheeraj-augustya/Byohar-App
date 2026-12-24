namespace Byohar.Shared.Wrapper
{
    public class PaginatedResult<T> : Result
    {
        public PaginatedResult(List<T> data)
        {
            Data = data;
        }

        public List<T> Data { get; set; }

        internal PaginatedResult(bool succeeded, List<T> data = default, List<string> messages = null, int count = 0, int page = 1, int pageSize = 10)
        {
            Data = data;
            CurrentPage = page;
            Succeeded = succeeded;
            PageSize = pageSize;
            TotalPages = pageSize == 0 ? 0 : (int)Math.Ceiling(count / (double)pageSize);
            TotalCount = count;
            StartIndex = TotalCount > 0 ? (page - 1) * pageSize + 1 : 0;
            EndIndex = (page - 1) * pageSize + pageSize <= TotalCount ? (page - 1) * pageSize + pageSize : TotalCount;
            Messages = messages;
        }

        public static PaginatedResult<T> Failure(List<string> messages)
        {
            return new PaginatedResult<T>(false, default, messages);
        }

        public static PaginatedResult<T> Failure(string message)
        {

            return new PaginatedResult<T>(false, default, new List<string> { message });
        }

        public static PaginatedResult<T> Success(List<T> data, int count, int page, int pageSize)
        {
            return new PaginatedResult<T>(true, data, null, count, page, pageSize);
        }

        /// <summary>The same page, with each row turned into something else.</summary>
        public PaginatedResult<TOut> Map<TOut>(Func<T, TOut> row)
        {
            var page = PaginatedResult<TOut>.Success(Data.Select(row).ToList(), TotalCount, CurrentPage, PageSize);
            page.Messages = [];
            return page;
        }

        public IEnumerable<object> ToListAsync()
        {
            throw new NotImplementedException();
        }

        public int CurrentPage { get; set; }

        public int TotalPages { get; set; }

        public int TotalCount { get; set; }
        public int PageSize { get; set; }

        public int StartIndex { get; set; }
        public int EndIndex { get; set; }

        public bool HasPreviousPage => CurrentPage > 1;

        public bool HasNextPage => CurrentPage < TotalPages;
    }
}