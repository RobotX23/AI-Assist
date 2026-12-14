
using Markdig;

namespace WpfApp1
{
    /// <summary>
    /// Преобразует ответ в HTML с общей тёмной темой и ограничениями загрузки ресурсов.
    /// Входной HTML отключён в Markdig; разрешённые картинки предварительно проверяются ImageValidationService.
    /// </summary>
    public static class MarkdownService
    {
        private static readonly MarkdownPipeline Pipeline =
            new MarkdownPipelineBuilder()
                .UseAdvancedExtensions()
                .DisableHtml()
                .Build();

        /// <summary>
        /// Создаёт полный HTML-документ для WebView2 с поддержкой таблиц, списков и форматирования.
        /// Политика CSP допускает изображения только с виртуального локального хоста knowledge.local.
        /// </summary>
        public static string ConvertToHtml(
            string markdown)
        {
            string content = Markdown.ToHtml(
                markdown ?? string.Empty,
                Pipeline);

            return """
                <!DOCTYPE html>
                <html lang="ru">
                <head>
                    <meta charset="utf-8">

                    <meta http-equiv="Content-Security-Policy"
                          content="default-src 'none';
                          img-src https://knowledge.local;
                          style-src 'unsafe-inline';
                          base-uri 'none';
                          form-action 'none';">

                    <style>
                        body {
                            background: #191d25;
                            color: #e5e7eb;
                            font-family: 'Segoe UI', sans-serif;
                            font-size: 16px;
                            line-height: 1.7;
                            padding: 24px;
                            overflow-wrap: anywhere;
                        }

                        h1, h2, h3 {
                            color: #ffffff;
                            margin-top: 22px;
                            margin-bottom: 12px;
                        }

                        h1 {
                            font-size: 26px;
                        }

                        h2 {
                            font-size: 22px;
                        }

                        h3 {
                            font-size: 18px;
                        }

                        strong {
                            color: #ffffff;
                        }

                        a {
                            color: #929dff;
                        }

                        img {
                            display: block;
                            max-width: 100%;
                            height: auto;
                            margin: 16px 0;
                            border-radius: 8px;
                            border: 1px solid #374151;
                        }

                        table {
                            width: 100%;
                            border-collapse: collapse;
                            margin: 16px 0;
                        }

                        th, td {
                            border: 1px solid #374151;
                            padding: 10px;
                            text-align: left;
                        }

                        th {
                            background: #292e39;
                        }

                        code {
                            background: #292e39;
                            color: #a5b4fc;
                            padding: 3px 6px;
                            border-radius: 4px;
                        }

                        pre {
                            background: #111318;
                            padding: 16px;
                            border-radius: 8px;
                            overflow-x: auto;
                        }

                        blockquote {
                            border-left: 4px solid #929dff;
                            margin: 12px 0;
                            padding: 8px 16px;
                            background: #20242e;
                        }

                        hr {
                            border: none;
                            border-top: 1px solid #374151;
                            margin: 24px 0;
                        }

                        li {
                            margin-bottom: 8px;
                        }
                    </style>
                </head>

                <body>
                """
                + content +
                """
                </body>
                </html>
                """;
        }
    }
}
