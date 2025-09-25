using AnalisisVentas.Models;
using CsvHelper;
using CsvHelper.Configuration;
using Dapper;
using Dapper.Contrib.Extensions;
using System.Data.SqlClient;
using System.Globalization;

string connectionString = "Server=(localdb)\\MSSQLLocalDB;Database=AnalisisVentas;Trusted_Connection=True;";

string customersPath = "customers.csv";
string productsPath = "products.csv";
string ordersPath = "orders.csv";
string orderDetailsPath = "order_details.csv";

InsertCustomers(customersPath, connectionString, out var customerMap);
InsertProducts(productsPath, connectionString, out var productMap);
InsertOrders(ordersPath, connectionString, customerMap, out var orderMap);
InsertOrderDetails(orderDetailsPath, connectionString, orderMap, productMap);

Console.WriteLine("✅ ETL Finalizado. Datos cargados en la BD.");

// ---------------- MÉTODOS ----------------

static void InsertCustomers(string filePath, string connectionString, out Dictionary<int, int> customerMap)
{
    using var reader = new StreamReader(filePath);
    using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture));

    var records = csv.GetRecords<Customer>().ToList();
    records.ForEach(c => c.Email = c.Email?.Trim().ToLowerInvariant());

    var grouped = records.GroupBy(c => c.Email);
    var uniqueCustomers = grouped.Select(g => g.First()).ToList();
    var rejectedCustomers = grouped.Where(g => g.Count() > 1).SelectMany(g => g.Skip(1)).ToList();

    customerMap = new Dictionary<int, int>();

    using var connection = new SqlConnection(connectionString);
    connection.Open();

    foreach (var customer in uniqueCustomers)
    {
        int oldId = customer.CustomerID;
        customer.CustomerID = 0;

        var exists = connection.ExecuteScalar<int>(
            "SELECT COUNT(1) FROM Customers WHERE Email = @Email", new { customer.Email });

        if (exists == 0)
        {
            int newId = (int)connection.Insert(customer);
            customerMap[oldId] = newId;
        }
        else
        {
            connection.Execute(@"
                INSERT INTO Customers_Errors (FirstName, LastName, Email, Phone, City, Country, ErrorReason) 
                VALUES (@FirstName, @LastName, @Email, @Phone, @City, @Country, 'Email duplicado en BD')", customer);
        }
    }

    foreach (var customer in rejectedCustomers)
    {
        connection.Execute(@"
            INSERT INTO Customers_Errors (FirstName, LastName, Email, Phone, City, Country, ErrorReason) 
            VALUES (@FirstName, @LastName, @Email, @Phone, @City, @Country, 'Duplicado en CSV')", customer);
    }

    Console.WriteLine($"📥 Insertados {customerMap.Count} registros en Customers");
    Console.WriteLine($"⚠️ Guardados {rejectedCustomers.Count} duplicados en Customers_Errors");
}

static void InsertProducts(string filePath, string connectionString, out Dictionary<int, int> productMap)
{
    using var reader = new StreamReader(filePath);
    using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture));

    var records = csv.GetRecords<Product>().ToList();
    productMap = new Dictionary<int, int>();

    using var connection = new SqlConnection(connectionString);
    connection.Open();

    foreach (var product in records)
    {
        int oldId = product.ProductID;
        product.ProductID = 0;

        int newId = (int)connection.Insert(product);
        productMap[oldId] = newId;
    }

    Console.WriteLine($"📥 Insertados {records.Count} registros en Products");
}

static void InsertOrders(string filePath, string connectionString, Dictionary<int, int> customerMap, out Dictionary<int, int> orderMap)
{
    using var reader = new StreamReader(filePath);
    using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture));

    var records = csv.GetRecords<Order>().ToList();
    orderMap = new Dictionary<int, int>();

    using var connection = new SqlConnection(connectionString);
    connection.Open();

    int inserted = 0;
    foreach (var order in records)
    {
        int oldId = order.OrderID;
        order.OrderID = 0;

        if (DateTime.TryParse(order.OrderDate.ToString(), out var dt))
            order.OrderDate = dt;

        if (customerMap.ContainsKey(order.CustomerID))
        {
            order.CustomerID = customerMap[order.CustomerID];
            int newId = (int)connection.Insert(order);
            orderMap[oldId] = newId;
            inserted++;
        }
        else
        {
            Console.WriteLine($"⚠️ Orden descartada: no se encontró cliente con ID original {order.CustomerID}");
        }
    }

    Console.WriteLine($"📥 Insertados {inserted} registros en Orders");
}

static void InsertOrderDetails(string filePath, string connectionString, Dictionary<int, int> orderMap, Dictionary<int, int> productMap)
{
    using var reader = new StreamReader(filePath);
    using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture));

    var records = csv.GetRecords<OrderDetail>().ToList();

    using var connection = new SqlConnection(connectionString);
    connection.Open();

    int inserted = 0;
    foreach (var detail in records)
    {
        detail.DetailID = 0;

        if (orderMap.ContainsKey(detail.OrderID) && productMap.ContainsKey(detail.ProductID))
        {
            detail.OrderID = orderMap[detail.OrderID];
            detail.ProductID = productMap[detail.ProductID];
            connection.Insert(detail);
            inserted++;
        }
        else
        {
            Console.WriteLine($"⚠️ Detail descartado: OrderID {detail.OrderID} o ProductID {detail.ProductID} no existen en la BD");
        }
    }

    Console.WriteLine($"📥 Insertados {inserted} registros en Order_Details");
}

