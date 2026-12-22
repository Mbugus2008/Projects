using Matatu_Dashboard.Models;
using Matatu_Dashboard.Services;
using Microsoft.AspNetCore.Mvc;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Matatu_Dashboard.Controllers;

/// <summary>
/// Portal mirror of the BC "New Payment/Receipt" workflow (BC pages 50109 + 50111):
/// list the unposted bank payments/receipts, edit the card and its lines, post them.
/// The user signs in with their own BC (Windows) credentials; every BC call runs as that user.
/// </summary>
public class EmbakasiPaymentsController : Controller
{
    private readonly EmbakasiAuthService _auth;
    private readonly EmbakasiPaymentsService _payments;

    private static readonly JsonSerializerOptions LookupJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public EmbakasiPaymentsController(EmbakasiAuthService auth, EmbakasiPaymentsService payments)
    {
        _auth = auth;
        _payments = payments;
    }

    // ------------------------------------------------------------ sign in

    [HttpGet]
    public IActionResult Login(string? returnUrl)
    {
        if (_auth.GetSession(HttpContext) is not null)
        {
            return Redirect(SafeReturn(returnUrl));
        }

        ViewData["Title"] = "Embakasi Shuttle - Sign in";
        ViewData["HideNav"] = true;
        return View(new EmbakasiLoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(EmbakasiLoginViewModel form, CancellationToken cancellationToken)
    {
        ViewData["Title"] = "Embakasi Shuttle - Sign in";
        ViewData["HideNav"] = true;

        var session = await _auth.SignInAsync(HttpContext, form.UserName ?? string.Empty, form.Password ?? string.Empty, cancellationToken);
        if (session is null)
        {
            form.ErrorMessage = "Wrong user name or password, or this user cannot access the EmbaShuttle company.";
            form.Password = null;
            return View(form);
        }

        return Redirect(SafeReturn(form.ReturnUrl));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Logout()
    {
        _auth.SignOut(HttpContext);
        return RedirectToAction(nameof(Login));
    }

    // ------------------------------------------------------------ list

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        ViewData["Title"] = "Embakasi Shuttle - New Payments/Receipts";
        ViewData["User"] = session.DisplayName;

        var model = new EmbakasiPaymentsListViewModel { UserName = session.DisplayName };
        var lookupsTask = LoadLookupsAsync(session, cancellationToken);
        try
        {
            model.Rows = await _payments.GetOpenPaymentsAsync(session, cancellationToken);
        }
        catch (Exception ex)
        {
            model.ErrorMessage = ex.Message;
        }

        model.Lookups = await lookupsTask;

        return View(model);
    }

    // ------------------------------------------------------------ new

    [HttpGet]
    public async Task<IActionResult> New(CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        ViewData["Title"] = "Embakasi Shuttle - New Payment/Receipt";
        ViewData["User"] = session.DisplayName;

        var model = new EmbakasiPaymentCardViewModel
        {
            IsNew = true,
            UserName = session.DisplayName,
            PostingDate = DateTime.Today,
            Lookups = await LoadLookupsAsync(session, cancellationToken)
        };

        return View("Card", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromForm] EmbakasiPaymentForm form, CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        try
        {
            var documentNo = await _payments.CreatePaymentAsync(session, form, cancellationToken);

            // detail lines typed in the New Payment/Receipt popup
            var lineType = string.Equals(form.PostingType, "Receipts", StringComparison.OrdinalIgnoreCase) ? "Receipt" : "Payment";
            var added = 0;
            var lineErrors = new List<string>();
            foreach (var detail in form.Details ?? new List<EmbakasiPaymentLineForm>())
            {
                if (detail is null)
                {
                    continue;
                }

                var isEmpty = string.IsNullOrWhiteSpace(detail.AccountNo) && detail.Amount == 0 && string.IsNullOrWhiteSpace(detail.PostingDescription);
                if (isEmpty)
                {
                    continue;
                }

                detail.DocumentNo = documentNo;
                detail.DocumentType = lineType;

                try
                {
                    await _payments.AddLineAsync(session, detail, cancellationToken);
                    added++;
                }
                catch (Exception ex)
                {
                    lineErrors.Add(ex.Message);
                }
            }

            if (lineErrors.Count > 0)
            {
                TempData["FlashError"] = $"Document {documentNo} created, but a detail line failed: {lineErrors[0]}";
            }
            else
            {
                TempData["Flash"] = $"Document {documentNo} created" + (added > 0 ? $" with {added} detail line{(added == 1 ? string.Empty : "s")}" : string.Empty) + " - review the details, then Post.";
            }

            return RedirectToAction(nameof(Card), new { id = documentNo });
        }
        catch (Exception ex)
        {
            ViewData["Title"] = "Embakasi Shuttle - New Payment/Receipt";
            ViewData["User"] = session.DisplayName;

            var model = new EmbakasiPaymentCardViewModel
            {
                IsNew = true,
                UserName = session.DisplayName,
                ErrorMessage = ex.Message,
                PostingType = form.PostingType ?? "Payments",
                PostingTo = form.PostingTo ?? string.Empty,
                AccountType = form.AccountType ?? "G/L Account",
                MemberNo = form.MemberNo ?? string.Empty,
                AccountNo = form.AccountNo ?? string.Empty,
                Amount = form.Amount,
                PostingDate = form.PostingDate,
                PostingDescription = form.PostingDescription ?? string.Empty,
                ExternalDocumentNo = form.ExternalDocumentNo ?? string.Empty,
                PaymentMethod = form.PaymentMethod ?? string.Empty,
                GlobalDimension1 = form.GlobalDimension1 ?? string.Empty,
                GlobalDimension2 = form.GlobalDimension2 ?? string.Empty,
                VehicleCode = form.VehicleCode ?? string.Empty,
                Lookups = await LoadLookupsAsync(session, cancellationToken)
            };

            return View("Card", model);
        }
    }

    // ------------------------------------------------------------ card

    [HttpGet]
    public async Task<IActionResult> Card(string id, CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        ViewData["User"] = session.DisplayName;
        ViewData["Title"] = $"Embakasi Shuttle - {id}";

        if (string.IsNullOrWhiteSpace(id))
        {
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var card = await _payments.GetPaymentAsync(session, id, cancellationToken);
            if (card is null)
            {
                TempData["FlashError"] = $"Document {id} was not found.";
                return RedirectToAction(nameof(Index));
            }

            card.UserName = session.DisplayName;
            card.Lookups = await LoadLookupsAsync(session, cancellationToken);
            return View(card);
        }
        catch (Exception ex)
        {
            return View(new EmbakasiPaymentCardViewModel
            {
                DocumentNo = id,
                UserName = session.DisplayName,
                ErrorMessage = ex.Message,
                Lookups = await LoadLookupsAsync(session, cancellationToken)
            });
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] EmbakasiPaymentForm form, CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        var documentNo = form.DocumentNo ?? string.Empty;
        try
        {
            await _payments.UpdatePaymentAsync(session, form, cancellationToken);
            TempData["Flash"] = $"Document {documentNo} saved.";
        }
        catch (Exception ex)
        {
            TempData["FlashError"] = ex.Message;
        }

        return RedirectToAction(nameof(Card), new { id = documentNo });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        try
        {
            await _payments.DeletePaymentAsync(session, id, cancellationToken);
            TempData["Flash"] = $"Document {id} deleted.";
        }
        catch (Exception ex)
        {
            TempData["FlashError"] = ex.Message;
            return RedirectToAction(nameof(Card), new { id });
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Post(string id, CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        try
        {
            await _payments.PostPaymentAsync(session, id, cancellationToken);
            TempData["Flash"] = $"Document {id} posted.";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex)
        {
            TempData["FlashError"] = ex.Message;
            return RedirectToAction(nameof(Card), new { id });
        }
    }

    // ------------------------------------------------------------ lines

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddLine([FromForm] EmbakasiPaymentLineForm form, CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        var documentNo = form.DocumentNo ?? string.Empty;
        try
        {
            var lineNo = await _payments.AddLineAsync(session, form, cancellationToken);
            TempData["Flash"] = $"Line {lineNo} added.";
        }
        catch (Exception ex)
        {
            TempData["FlashError"] = ex.Message;
        }

        return RedirectToAction(nameof(Card), new { id = documentNo });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteLine(string documentNo, string documentType, int lineNo, CancellationToken cancellationToken)
    {
        var session = _auth.GetSession(HttpContext);
        if (session is null)
        {
            return RequireLogin();
        }

        try
        {
            await _payments.DeleteLineAsync(session, documentNo, documentType, lineNo, cancellationToken);
            TempData["Flash"] = $"Line {lineNo} removed.";
        }
        catch (Exception ex)
        {
            TempData["FlashError"] = ex.Message;
        }

        return RedirectToAction(nameof(Card), new { id = documentNo });
    }

    // ------------------------------------------------------------ helpers

    private async Task<EmbakasiLookups> LoadLookupsAsync(EmbakasiUserSession session, CancellationToken cancellationToken)
    {
        EmbakasiLookups lookups;
        try
        {
            lookups = await _payments.GetLookupsAsync(session, cancellationToken);
        }
        catch
        {
            lookups = new EmbakasiLookups();
        }

        ViewData["LookupsJson"] = JsonSerializer.Serialize(lookups, LookupJsonOptions);
        return lookups;
    }

    private IActionResult RequireLogin()
    {
        var returnUrl = Request.Path.HasValue ? Request.Path.Value : null;
        if (Request.QueryString.HasValue)
        {
            returnUrl += Request.QueryString.Value;
        }

        return RedirectToAction(nameof(Login), new { returnUrl });
    }

    private string SafeReturn(string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\"))
        {
            return returnUrl;
        }

        return Url.Action(nameof(Index)) ?? "/embakasi/payments";
    }
}
