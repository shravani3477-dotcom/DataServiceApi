using DataServiceApi.Models;
using DataServiceApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace DataServiceApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductsController : ControllerBase
{
    private readonly ProductService _service;
    public ProductsController(ProductService service) => _service = service;

    // GET api/products?category=Electronics   (disconnected + cached)
    [HttpGet]
    public async Task<ActionResult<CatalogResult>> GetCatalog([FromQuery] string? category)
        => Ok(await _service.GetCatalogAsync(category));

    // GET api/products/3   (connected + cached)
    [HttpGet("{id:int}")]
    public async Task<ActionResult<Product>> GetById(int id)
    {
        var product = await _service.GetByIdAsync(id);
        return product is null ? NotFound(new { message = $"Product {id} not found." }) : Ok(product);
    }

    // POST api/products
    [HttpPost]
    public async Task<ActionResult<Product>> Create(Product product)
    {
        var created = await _service.CreateAsync(product);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    // PUT api/products/3
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, Product product)
    {
        product.Id = id;
        return await _service.UpdateAsync(product) ? NoContent() : NotFound();
    }

    // DELETE api/products/3
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
        => await _service.DeleteAsync(id) ? NoContent() : NotFound();
}
