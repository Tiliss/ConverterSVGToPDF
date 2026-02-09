using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Svg;
using PdfSharp.Pdf;
using PdfSharp.Drawing;

namespace SvgToPdfConverter
{
    class Program
    {
        static readonly HttpClient client = new HttpClient();
        static string baseUrl = "";
        static bool keepUpdating = true;

        static async Task Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.Title = "SVG to PDF Converter";

            PrintHeader();

            Console.Write("Ссылка: ");
            baseUrl = Convert.ToString(Console.ReadLine());
            Console.WriteLine("\n");

            // 1. Определяем количество слайдов с красивым счетчиком
            Console.WriteLine("Поиск слайдов...\n");
            int totalSlides = await FindTotalSlidesWithCounterAsync();

            if (totalSlides == 0)
            {
                Console.WriteLine("Слайды не найдены");
                PressAnyKey();
                return;
            }

            Console.WriteLine($"\n Найдено слайдов: {totalSlides}\n");

            // 2. Скачиваем слайды с прогресс-баром
            string tempDir = "temp_svg";
            Directory.CreateDirectory(tempDir);

            Console.WriteLine("Скачивание слайдов...\n");
            int downloaded = await DownloadSlidesWithProgressAsync(totalSlides, tempDir);

            Console.WriteLine($"\n Скачано: {downloaded}/{totalSlides} слайдов\n");

            if (downloaded == 0)
            {
                Console.WriteLine("Нет скачанных слайдов");
                Directory.Delete(tempDir, true);
                PressAnyKey();
                return;
            }

            // 3. Конвертация в PDF с прогресс-баром
            Console.WriteLine("Конвертация в PDF...\n");
            int pageCount = await ConvertToPdfWithProgressAsync(tempDir, downloaded);

            // 4. Очистка и отчет
            try
            {
                Directory.Delete(tempDir, true);
                Console.WriteLine("\nВременные файлы удалены");
            }
            catch { }

            PressAnyKey();
        }

        static async Task<int> FindTotalSlidesWithCounterAsync()
        {
            int foundSlides = 0;
            int checkCount = 0;
            DateTime startTime = DateTime.Now;

            // Запускаем обновление счетчика в отдельном потоке
            var cancellationTokenSource = new System.Threading.CancellationTokenSource();
            var updateTask = Task.Run(() => UpdateCounterLoop(cancellationTokenSource.Token,
                () => foundSlides, () => checkCount, startTime));

            try
            {
                for (int i = 1; i <= 1000; i++)
                {
                    checkCount = i;

                    using (var response = await client.GetAsync(baseUrl + i,
                           HttpCompletionOption.ResponseHeadersRead))
                    {
                        if (response.IsSuccessStatusCode)
                        {
                            foundSlides = i;
                        }
                        else if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                        {
                            break;
                        }
                        else
                        {
                            // Другая ошибка HTTP
                            break;
                        }
                    }

                    // Оптимизация скорости проверки
                    if (i < 10) await Task.Delay(10);
                    else if (i < 50) await Task.Delay(5);
                    else await Task.Delay(2);
                }
            }
            catch
            {
                // Игнорируем ошибки сети
            }
            finally
            {
                // Останавливаем задачу обновления
                cancellationTokenSource.Cancel();
                await updateTask; // Ждем завершения задачи обновления
                UpdateCounterDisplay(foundSlides, checkCount, startTime, true);
            }

            return foundSlides;
        }

        static async Task UpdateCounterLoop(System.Threading.CancellationToken cancellationToken,
            Func<int> getFoundSlides, Func<int> getCheckedCount, DateTime startTime)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                UpdateCounterDisplay(getFoundSlides(), getCheckedCount(), startTime);

                try
                {
                    await Task.Delay(100, cancellationToken); // Обновляем 10 раз в секунду
                }
                catch (TaskCanceledException)
                {
                    // Задача отменена - выходим
                    break;
                }
            }
        }

        static void UpdateCounterDisplay(int foundSlides, int checkedCount, DateTime startTime, bool final = false)
        {
            TimeSpan elapsed = DateTime.Now - startTime;
            double slidesPerSecond = checkedCount > 0 ? checkedCount / elapsed.TotalSeconds : 0;

            Console.SetCursorPosition(0, Console.CursorTop);

            if (final)
            {
                Console.Write($"Проверено: {checkedCount} | Найдено: {foundSlides} | ");
                Console.Write($"Время: {elapsed.TotalSeconds:F1}с | ");
                Console.Write($"Скорость: {slidesPerSecond:F1} слайд/сек");
            }
            else
            {
                Console.Write($"Проверяю: {checkedCount} | Найдено: {foundSlides} | ");
                Console.Write($"Время: {elapsed.TotalSeconds:F1}с | ");
                Console.Write($"Скорость: {slidesPerSecond:F1} слайд/сек");
            }
        }

        static async Task<int> DownloadSlidesWithProgressAsync(int totalSlides, string tempDir)
        {
            int downloaded = 0;
            DateTime startTime = DateTime.Now;

            Console.CursorVisible = false;

            for (int i = 1; i <= totalSlides; i++)
            {
                try
                {
                    string svgContent = await client.GetStringAsync(baseUrl + i);
                    File.WriteAllText(Path.Combine(tempDir, $"slide_{i:000}.svg"), svgContent);
                    downloaded++;

                    // Обновляем прогресс-бар каждые 5 слайдов или последний
                    if (i % 5 == 0 || i == totalSlides)
                    {
                        UpdateDownloadProgress(i, totalSlides, downloaded, startTime);
                    }
                }
                catch
                {
                    // Пропускаем ошибки
                }

                await Task.Delay(20);
            }

            Console.CursorVisible = true;
            return downloaded;
        }

        static void UpdateDownloadProgress(int current, int total, int successful, DateTime startTime)
        {
            double progress = (double)current / total;
            int barWidth = 50;
            int progressWidth = (int)(barWidth * progress);

            TimeSpan elapsed = DateTime.Now - startTime;
            double estimatedTotal = elapsed.TotalSeconds / progress;
            TimeSpan remaining = TimeSpan.FromSeconds(estimatedTotal - elapsed.TotalSeconds);

            Console.SetCursorPosition(0, Console.CursorTop);

            // Прогресс-бар
            Console.Write("[");
            Console.Write(new string('█', progressWidth));
            Console.Write(new string('░', barWidth - progressWidth));
            Console.Write("] ");

            // Проценты
            Console.Write($"{progress:P0} ");

            // Счетчики
            Console.Write($"{current}/{total} ");


            // Время
            Console.Write($"{elapsed:mm\\:ss}");

        }

        static async Task<int> ConvertToPdfWithProgressAsync(string tempDir, int totalSlides)
        {
            PdfDocument pdfDoc = new PdfDocument();
            var svgFiles = Directory.GetFiles(tempDir, "*.svg")
                .OrderBy(f => f)
                .ToArray();

            int processed = 0;
            int errors = 0;
            DateTime startTime = DateTime.Now;

            Console.CursorVisible = false;

            foreach (var svgFile in svgFiles)
            {
                processed++;

                try
                {
                    SvgDocument svgDocument = SvgDocument.Open(svgFile);
                    PdfPage page = pdfDoc.AddPage();

                    if (svgDocument.Width > 0 && svgDocument.Height > 0)
                    {
                        page.Width = XUnit.FromMillimeter(svgDocument.Width.Value);
                        page.Height = XUnit.FromMillimeter(svgDocument.Height.Value);
                    }

                    XGraphics gfx = XGraphics.FromPdfPage(page);

                    using (var bitmap = svgDocument.Draw())
                    using (var stream = new MemoryStream())
                    {
                        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                        stream.Position = 0;
                        XImage image = XImage.FromStream(stream);
                        gfx.DrawImage(image, 0, 0, page.Width, page.Height);
                    }
                }
                catch
                {
                    errors++;
                    // Добавляем страницу с ошибкой
                    PdfPage errorPage = pdfDoc.AddPage();
                    errorPage.Size = PdfSharp.PageSize.A4;
                    XGraphics errorGfx = XGraphics.FromPdfPage(errorPage);
                    XFont errorFont = new XFont("Arial", 12);
                    errorGfx.DrawString($"Ошибка: {Path.GetFileName(svgFile)}",
                        errorFont, XBrushes.Red, 50, 50);
                }

                // Обновляем прогресс каждые 5 слайдов
                if (processed % 5 == 0 || processed == svgFiles.Length)
                {
                    UpdateConvertProgress(processed, svgFiles.Length, errors, startTime);
                }
            }

            Console.CursorVisible = true;

            int pageCount = pdfDoc.PageCount;
            string pdfPath = $"Presentation_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";
            pdfDoc.Save(pdfPath);
            pdfDoc.Close();

            Console.WriteLine($"\nСохранен: {pdfPath}");
            return pageCount;
        }

        static void UpdateConvertProgress(int current, int total, int errors, DateTime startTime)
        {
            double progress = (double)current / total;
            int barWidth = 50;
            int progressWidth = (int)(barWidth * progress);

            TimeSpan elapsed = DateTime.Now - startTime;
            double estimatedTotal = elapsed.TotalSeconds / progress;
            TimeSpan remaining = TimeSpan.FromSeconds(estimatedTotal - elapsed.TotalSeconds);

            Console.SetCursorPosition(0, Console.CursorTop);

            // Прогресс-бар
            Console.Write("[");
            Console.Write(new string('▓', progressWidth));
            Console.Write(new string('▒', barWidth - progressWidth));
            Console.Write("] ");

            // Проценты
            Console.Write($"{progress:P0} ");

            // Счетчики
            Console.Write($"{current}/{total} ");

            // Время
            Console.Write($"{elapsed:mm\\:ss} ");


            // Очищаем остаток строки
            Console.Write(new string(' ', Console.WindowWidth - Console.CursorLeft));
        }

        static void PrintHeader()
        {
            Console.Clear();
            Console.WriteLine("╔══════════════════════════════════════════╗");
            Console.WriteLine("║         SVG to PDF Converter v1.0        ║");
            Console.WriteLine("║        Real-time Progress Display        ║");
            Console.WriteLine("╚══════════════════════════════════════════╝\n");
        }

        static void PressAnyKey()
        {
            Console.WriteLine("\n\nНажмите любую клавишу для выхода...");
            Console.ReadKey();
        }
    }
}